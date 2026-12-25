using System;
using System.Collections.Generic;
using Obstacles;
using UnityEngine;
using UnityEngine.Rendering;
using Utils.Inputs;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor
{
    /// <summary>
    /// The visuals of the game's rotation sphere (E7): an instance of <c>ObstacleManager.obstacleGizmosPrefab</c>
    /// driven only through <see cref="ObstacleGizmo"/>'s rotation methods, exactly as <c>Obstacle</c> drives it
    /// (EnableRotation, SetRotationSphere, UpdateStartGrabPosition, UpdateGrabPosition, UpdateGrab;
    /// Obstacle.cs:1106-1117, :1165-1171, :1274-1275, :1290-1293). <c>ObstacleGizmo.Initialize</c> is not called: it
    /// takes a shadow-projector camera from the CameraManager pool and reads the player's current obstacle. The
    /// gizmo's own Update (shadow projection) and its follow easing are disabled, and the translate, anchor-snap and
    /// projector parts are hidden. If the prefab is missing, a plain transparent sphere and a grab marker stand in.
    /// </summary>
    internal sealed class RotationSphere
    {
        private GameObject _root;
        private ObstacleGizmo _gizmo;
        private Transform _fallbackSphere, _fallbackGrab;
        private bool _built, _grabShown, _shown;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public void Show(InputsUtils.Sphere sphere, Vector3 startGrab, Vector3 grab, bool grabbing, Camera cam, Material fallbackMat)
        {
            if (!_built || !_root) Build(cam, fallbackMat);
            if (!_root) return;
            if (!_root.activeSelf) _root.SetActive(true);
            _shown = true;
            Try("enable", () =>
            {
                if (!_gizmo) return;
                _gizmo.EnableRotation(enable: true, isFree: true, obstacle: null);
                _gizmo.UpdateGrab(grabbing); // as Obstacle.EnableRotation (Obstacle.cs:1112)
            });
            _grabShown = grabbing;
            Update(sphere, startGrab, grab, grabbing);
        }

        /// <summary>Obstacle.UpdateRotationGizmo (Obstacle.cs:1165-1171) plus UpdateGrab when the grab state changes.</summary>
        public void Update(InputsUtils.Sphere sphere, Vector3 startGrab, Vector3 grab, bool grabbing)
        {
            if (!_shown || !_root) return;
            var marker = grab + sphere.GetNormal(grab) * 0.1f;
            if (_gizmo)
            {
                Try("update", () =>
                {
                    _gizmo.SetRotationSphere(sphere);
                    _gizmo.UpdateStartGrabPosition(startGrab);
                    _gizmo.UpdateStartGrabRotation(Quaternion.identity);
                    _gizmo.UpdateGrabPosition(marker);
                    if (grabbing != _grabShown) _gizmo.UpdateGrab(grabbing);
                });
            }
            else if (_fallbackSphere)
            {
                _fallbackSphere.position = sphere.center;
                _fallbackSphere.localScale = Vector3.one * (sphere.radius * 2f);
                _fallbackGrab.position = marker;
                _fallbackGrab.localScale = Vector3.one * (grabbing ? 0.6f : 0.4f);
            }
            _grabShown = grabbing;
        }

        public void Hide()
        {
            if (!_shown) return;
            _shown = false;
            if (!_root) return;
            Try("disable", () =>
            {
                if (!_gizmo) return;
                _gizmo.EnableRotation(enable: false, isFree: false, obstacle: null);
                if (_gizmo.translateGizmo) _gizmo.translateGizmo.SetActive(false); // EnableRotation(false) shows it
            });
            _root.SetActive(false);
        }

        public void Dispose()
        {
            _shown = false;
            if (_root) UObject.Destroy(_root);
            _root = null;
            _gizmo = null;
            _fallbackSphere = _fallbackGrab = null;
            _built = false;
        }

        private void Build(Camera cam, Material fallbackMat)
        {
            _built = true;
            if (_root) UObject.Destroy(_root);
            _root = new GameObject("MapEditorRotationSphere");
            _root.SetActive(false); // children instantiated under it wake only when it is shown
            try
            {
                var om = ObstacleManager.instance;
                var prefab = om ? om.obstacleGizmosPrefab : null;
                if (!prefab) throw new InvalidOperationException("ObstacleManager.obstacleGizmosPrefab is missing in this level");
                var go = UObject.Instantiate(prefab, _root.transform, false);
                var g = go.GetComponent<ObstacleGizmo>();
                if (!g) throw new InvalidOperationException("the gizmo prefab has no ObstacleGizmo");
                g.enabled = false;           // its Update only drives the shadow projection of a target obstacle
                g.shadowProjector = null;    // never hand a pooled projector camera back on OnDisable
                if (g.followTarget) g.followTarget.enabled = false;
                if (g.translateGizmo) g.translateGizmo.SetActive(false);
                if (g.anchorSnapGizmo) { g.anchorSnapGizmo.enabled = false; g.anchorSnapGizmo.gameObject.SetActive(false); }
                foreach (var p in new[] { g.projectedObjectLeft, g.projectedObjectRight, g.projectedObjectUp, g.projectedObjectDown, g.projectedObjectForward, g.projectedObjectBackward })
                    if (p != null && p.root) p.root.SetActive(false);
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                try
                {
                    var player = EditorController.Instance ? EditorController.Instance.Player : null;
                    if (player) g.UpdateMaterials(player); // as Obstacle.SetState (Obstacle.cs:508)
                }
                catch (Exception e) { LogOnce("colors", $"[Editor] rotation sphere: player colours not applied (logged once): {e.Message}"); }
                MakeVisible(go, cam);
                _gizmo = g;
                if (Logged.Add("built")) Plugin.Log.LogInfo("[Editor] rotation sphere: using the game's obstacle gizmo prefab");
            }
            catch (Exception e)
            {
                LogOnce("prefab", $"[Editor] rotation sphere: the game's gizmo is unavailable, using a plain sphere (logged once): {e.Message}");
                foreach (Transform child in _root.transform) UObject.Destroy(child.gameObject);
                _gizmo = null;
                _fallbackSphere = Primitive(PrimitiveType.Sphere, "Sphere", fallbackMat);
                _fallbackGrab = Primitive(PrimitiveType.Cube, "Grab", fallbackMat);
            }
        }

        // The gizmo's renderers must be on a layer the editor camera draws; any that is culled goes to layer 2.
        private static void MakeVisible(GameObject go, Camera cam)
        {
            if (!cam) return;
            int moved = 0;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if ((cam.cullingMask & (1 << r.gameObject.layer)) != 0) continue;
                r.gameObject.layer = 2;
                moved++;
            }
            if (moved > 0) LogOnce("layers", $"[Editor] rotation sphere: {moved} gizmo renderer(s) were on layers the editor camera culls; moved to layer 2");
        }

        private Transform Primitive(PrimitiveType type, string name, Material mat)
        {
            var p = GameObject.CreatePrimitive(type);
            foreach (var c in p.GetComponents<Collider>()) UObject.Destroy(c);
            p.name = name;
            p.layer = 2;
            p.transform.SetParent(_root.transform, false);
            var r = p.GetComponent<Renderer>();
            if (r) { r.shadowCastingMode = ShadowCastingMode.Off; if (mat) r.sharedMaterial = mat; }
            return p.transform;
        }

        private static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { LogOnce(what, $"[Editor] rotation sphere: {what} failed (logged once): {e}"); }
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(msg);
        }
    }
}
