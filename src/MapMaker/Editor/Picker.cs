using MapMaker.Building;
using MapMaker.Format.Catalog;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace MapMaker.Editor
{
    /// <summary>
    /// Mouse picking of live pieces (spike §5): a ray from the editor camera through the mouse against layer 0
    /// (Default, where the tile colliders live; layer 16 copies and the cars are masked out), walked up to the direct
    /// child of <see cref="LiveScene.Root"/>. Pieces without a layer-0 collider (some scenery) are found by a second
    /// pass on their renderer bounds, as are <c>asset/</c> pieces, part by part (each by its own box; their solid
    /// colliders are on layer 16 only).
    /// </summary>
    public sealed class Picker
    {
        public const int PickMask = 1 << 0;
        /// <summary>
        /// For rays that land on things (surface snap, test drive from the view): also solid assets, on layer 16. Skip
        /// other layer-16 hits with <see cref="IsRoadCopy"/>.
        /// </summary>
        public const int LandMask = PickMask | (1 << AssetMeshes.SolidLayer);
        internal static bool IsRoadCopy(Collider c) =>
            c && c.gameObject.layer == AssetMeshes.SolidLayer && c.name != AssetMeshes.ColliderName;
        private const float FlatTrapHeight = 1.5f;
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
                var ui = MapMaker.Editor.UI.EditorCanvas.Instance;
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
        public int PickPieceIndex(Vector2 screenPos) => Pick(screenPos, out _, out _);

        /// <summary>
        /// What is under the mouse: the index of a piece (marker -1), or the position in <paramref name="markers"/> of a
        /// marker visual (piece -1), whichever is nearer; both -1 for nothing. The marker visuals have no colliders:
        /// their renderer bounds are tested (inactive or null entries are skipped).
        /// </summary>
        public int PickPieceOrMarker(IReadOnlyList<GameObject> markers, out int marker)
        {
            marker = -1;
            if (Mouse.current == null || PointerOverUi()) return -1;
            int piece = Pick(Mouse.current.position.ReadValue(), out float dist, out var ray);
            if (!ray.HasValue || markers == null) return piece;
            try
            {
                for (int k = 0; k < markers.Count; k++)
                {
                    var go = markers[k];
                    if (!go || !go.activeInHierarchy) continue;
                    var b = MarkerBounds(go);
                    if (b.HasValue && b.Value.IntersectRay(ray.Value, out float d) && d < dist) { marker = k; dist = d; }
                }
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; Plugin.Log.LogError($"[Editor] picking failed (logged once): {e}"); }
            }
            return marker >= 0 ? -1 : piece;
        }

        // The marker's own renderers (the selection highlight's overlays excluded).
        private static Bounds? MarkerBounds(GameObject go)
        {
            Bounds? all = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r.gameObject.name == SelectionHighlight.OverlayName) continue;
                if (all.HasValue) { var x = all.Value; x.Encapsulate(r.bounds); all = x; }
                else all = r.bounds;
            }
            return all;
        }

        // The piece under screenPos (or -1), the distance to it or to whatever occludes (MaxDistance for nothing), and the ray.
        private int Pick(Vector2 screenPos, out float distance, out Ray? rayOut)
        {
            distance = MaxDistance;
            rayOut = null;
            try
            {
                var cam = _camera();
                if (!cam || !_scene.Root) return -1;
                var ray = cam.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
                rayOut = ray;

                // The nearest hit overall decides: a piece is picked, anything else (stock level geometry) occludes.
                int n = Physics.RaycastNonAlloc(ray, _hits, MaxDistance, PickMask, QueryTriggerInteraction.Ignore);
                float nearest = MaxDistance;
                Collider nearestCol = null;
                for (int i = 0; i < n; i++)
                    if (_hits[i].collider && _hits[i].distance < nearest && !IsGhostCar(_hits[i].collider)) { nearest = _hits[i].distance; nearestCol = _hits[i].collider; }
                distance = nearest;
                int hit = nearestCol ? _scene.IndexOf(nearestCol.gameObject) : -1; // a map piece, or -1

                // Asset parts (their colliders are not on layer 0), collider-less pieces (some scenery) and flat
                // traps (a pad's middle has no collider): nearest bounds along the ray, in front of that hit. In front of
                // a map piece only asset parts count, or a large scenery box would take the clicks meant for a road.
                int best = hit;
                float bestDist = nearest;
                for (int i = 0; i < _scene.Count; i++)
                {
                    var go = _scene.Get(i);
                    if (!go) continue;
                    if (AssetIds.IsAsset(_scene.Session?.Doc.Pieces[i].Piece))
                    {
                        // Per part, not one box: the gap under a sign's board must not select it.
                        if (HitsOpenPart(go, ray, out float part) && part < bestDist) { best = i; bestDist = part; }
                        continue;
                    }
                    if (hit >= 0) continue;
                    bool hasCollider = HasPickableCollider(go);
                    if (hasCollider && !ObstacleIds.IsObstacle(_scene.Session?.Doc.Pieces[i].Piece)) continue;
                    var b = LiveScene.WorldBounds(go);
                    if (b.HasValue && (!hasCollider || b.Value.size.y <= FlatTrapHeight) && b.Value.IntersectRay(ray, out float d) && d < bestDist)
                    {
                        best = i;
                        bestDist = d;
                    }
                }
                distance = bestDist;
                return best;
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; Plugin.Log.LogError($"[Editor] picking failed (logged once): {e}"); }
                return -1;
            }
        }

        // The nearest renderer without a collider that the ray meets, by its mesh bounds in its own space (so a turned
        // part's box turns with it).
        private static bool HitsOpenPart(GameObject go, Ray ray, out float distance)
        {
            distance = float.MaxValue;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r.gameObject.name == SelectionHighlight.OverlayName || r.TryGetComponent<Collider>(out _)) continue;
                var mesh = CentrePivot.MeshOf(r);
                if (!mesh) continue;
                var toLocal = r.transform.worldToLocalMatrix;
                var local = new Ray(toLocal.MultiplyPoint3x4(ray.origin), toLocal.MultiplyVector(ray.direction));
                if (!mesh.bounds.IntersectRay(local, out float d)) continue;
                float world = Vector3.Distance(ray.origin, r.transform.localToWorldMatrix.MultiplyPoint3x4(local.GetPoint(d)));
                if (world < distance) distance = world;
            }
            return distance < float.MaxValue;
        }

        /// <summary>
        /// A collider of a game ghost car (the test-drive replay's <c>GhostCarController</c>, E7): editor raycasts
        /// (picking, surface snap) look through it.
        /// </summary>
        internal static bool IsGhostCar(Collider c) => c && c.GetComponentInParent<global::Player.GhostCarController>();

        private static bool HasPickableCollider(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>())
                if (c.enabled && !c.isTrigger && ((1 << c.gameObject.layer) & PickMask) != 0) return true;
            return false;
        }
    }
}
