using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace MapEditor.Editor
{
    /// <summary>
    /// Mouse picking of live pieces (spike §5): a ray from the editor camera through the mouse against layer 0
    /// (Default, where the tile colliders live; layer 16 copies and the cars are masked out), walked up to the direct
    /// child of <see cref="LiveScene.Root"/>. Pieces without a layer-0 collider (some scenery) are found by a second
    /// pass on their renderer bounds.
    /// </summary>
    public sealed class Picker
    {
        public const int PickMask = 1 << 0;
        public const float MaxDistance = 2000f;

        private readonly LiveScene _scene;
        private readonly Func<Camera> _camera;
        private readonly RaycastHit[] _hits = new RaycastHit[64];
        private static bool _loggedError;

        public Picker(LiveScene scene, Func<Camera> camera)
        {
            _scene = scene ?? throw new ArgumentNullException(nameof(scene));
            _camera = camera ?? (() => Camera.main);
        }

        /// <summary>True when the pointer is over uGUI (null-safe: there may be no EventSystem).</summary>
        public static bool PointerOverUi()
        {
            try
            {
                // The editor canvas raycasts only its own panels, so full-screen game HUD graphics do not count.
                var ui = MapEditor.Editor.UI.EditorCanvas.Instance;
                if (ui != null && ui.Visible) return ui.IsPointerOverUi();
                var es = EventSystem.current;
                return es != null && es.IsPointerOverGameObject();
            }
            catch { return false; }
        }

        /// <summary>Index of the piece under the mouse, or -1 (nothing, over UI, no camera).</summary>
        public int PickPieceIndex()
        {
            if (Mouse.current == null || PointerOverUi()) return -1;
            return PickPieceIndex(Mouse.current.position.ReadValue());
        }

        /// <summary>Index of the piece under <paramref name="screenPos"/> (pixels), or -1.</summary>
        public int PickPieceIndex(Vector2 screenPos)
        {
            try
            {
                var cam = _camera();
                if (!cam || !_scene.Root) return -1;
                var ray = cam.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));

                // The nearest hit overall decides: a piece is picked, anything else (stock level geometry) occludes.
                int n = Physics.RaycastNonAlloc(ray, _hits, MaxDistance, PickMask, QueryTriggerInteraction.Ignore);
                float nearest = MaxDistance;
                Collider nearestCol = null;
                for (int i = 0; i < n; i++)
                    if (_hits[i].collider && _hits[i].distance < nearest && !IsGhostCar(_hits[i].collider)) { nearest = _hits[i].distance; nearestCol = _hits[i].collider; }
                if (nearestCol)
                {
                    int index = _scene.IndexOf(nearestCol.gameObject);
                    if (index >= 0) return index;
                }

                // Collider-less pieces (some scenery): nearest renderer bounds along the ray, in front of that hit.
                int best = -1;
                float bestDist = nearest;
                for (int i = 0; i < _scene.Count; i++)
                {
                    var go = _scene.Get(i);
                    if (!go || HasPickableCollider(go)) continue;
                    var b = LiveScene.WorldBounds(go);
                    if (b.HasValue && b.Value.IntersectRay(ray, out float d) && d < bestDist)
                    {
                        best = i;
                        bestDist = d;
                    }
                }
                return best;
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; Plugin.Log.LogError($"[Editor] picking failed (logged once): {e}"); }
                return -1;
            }
        }

        /// <summary>
        /// A collider of a game ghost car (the test-drive replay's <c>GhostCarController</c>, E7): editor raycasts
        /// (picking, surface snap) look through it.
        /// </summary>
        internal static bool IsGhostCar(Collider c) => c && c.GetComponentInParent<global::Player.GhostCarController>();

        private static bool HasPickableCollider(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>())
                if (c.enabled && ((1 << c.gameObject.layer) & PickMask) != 0) return true;
            return false;
        }
    }
}
