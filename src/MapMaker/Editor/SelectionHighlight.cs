using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace MapMaker.Editor
{
    /// <summary>
    /// Highlight of the selected live pieces (E7 polish; every selected piece, one overlay set each). The game's own selection look (the
    /// <c>LayeredOutlineRenderPass</c> outline of obstacles moved to the "ObstacleDuringPlacement" layers,
    /// Obstacle.SetGizmoLayers / ObstacleManager.GetGizmoLayer) works by changing the object's layers, which would take
    /// the piece's colliders off the layer the picker and snaps use; so an overlay is used instead: a copy of each
    /// mesh renderer, grown about its mesh centre, with a transparent unlit editor-yellow material whose
    /// alpha pulses. Each copy is grown by a fixed world margin (<see cref="Margin"/> per side and axis, through the
    /// renderer's lossyScale) so flat tops do not z-fight; only LOD 0 renderers are copied. The copies are children of the piece (they follow a Move), layer 2, without colliders, and are
    /// skipped by <see cref="LiveScene.WorldBounds"/>. The piece's own materials are never touched.
    /// </summary>
    internal sealed class SelectionHighlight
    {
        public const string OverlayName = "MapMakerHighlight";
        public const float Margin = 0.03f; // metres per side (Sprites/Default and URP Unlit have no depth offset)
        private const float MaxFactor = 50f;
        private const float FlatGap = 0.02f; // less than the 0.03 m a flat item lies above its road
        private static readonly Color Yellow = new Color(1f, 0.76f, 0.18f, 1f); // #FFC22E

        // One overlay set per highlighted object.
        private readonly Dictionary<GameObject, List<GameObject>> _byTarget = new Dictionary<GameObject, List<GameObject>>();
        private readonly HashSet<GameObject> _failedTargets = new HashSet<GameObject>();
        private readonly HashSet<GameObject> _want = new HashSet<GameObject>();
        private readonly List<GameObject> _drop = new List<GameObject>();
        private Material _mat;
        private bool _failed;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Highlights every object of <paramref name="gos"/> (null or empty: none). Cheap when unchanged; call every frame.</summary>
        public void Set(IReadOnlyList<GameObject> gos)
        {
            _want.Clear();
            if (gos != null) foreach (var go in gos) if (go) _want.Add(go);
            _drop.Clear();
            foreach (var kv in _byTarget)
                if (!kv.Key || !_want.Contains(kv.Key) || (kv.Value.Count > 0 && !kv.Value[0])) _drop.Add(kv.Key);
            foreach (var go in _drop) Remove(go);
            if (!_failed)
                foreach (var go in _want)
                    if (!_byTarget.ContainsKey(go) && !_failedTargets.Contains(go)) Build(go); // a failed piece is not retried every frame
            Pulse();
        }

        private void Remove(GameObject target)
        {
            if (!_byTarget.TryGetValue(target, out var list)) return;
            foreach (var o in list) if (o) UObject.Destroy(o);
            _byTarget.Remove(target);
        }

        private void Build(GameObject go)
        {
            var overlays = new List<GameObject>();
            try
            {
                var mat = Material();
                if (!mat) { _failed = true; return; }
                var skip = new HashSet<Renderer>();
                foreach (var lg in go.GetComponentsInChildren<LODGroup>())
                {
                    var lods = lg.GetLODs();
                    for (int l = 1; l < lods.Length; l++)
                        foreach (var r0 in lods[l].renderers) if (r0) skip.Add(r0);
                }
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!mr.enabled || mr.gameObject.name == OverlayName || skip.Contains(mr)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (!mf || !mf.sharedMesh) continue;
                    // A draped mesh follows the road and has no flat axis: one copy, lifted off it whole.
                    if (mr.GetComponent<MapMaker.Building.Drape.Draped>())
                    {
                        overlays.Add(Overlay(mr.transform, mf.sharedMesh, mat, mr.transform.InverseTransformVector(go.transform.up * FlatGap), Vector3.one));
                        continue;
                    }
                    var mb = mf.sharedMesh.bounds;
                    var ls = mr.transform.lossyScale;
                    var f = new Vector3(Factor(mb.extents.x, ls.x), Factor(mb.extents.y, ls.y), Factor(mb.extents.z, ls.z));
                    var position = Vector3.Scale(mb.center, Vector3.one - f);
                    // A flat mesh (arrows, text) cannot grow out of its own plane, so its copy would flicker against it:
                    // one copy goes to each side instead, and the depth test hides the far one.
                    var lift = FlatLiftFor(mb.extents, ls);
                    overlays.Add(Overlay(mr.transform, mf.sharedMesh, mat, position + lift, f));
                    if (lift != Vector3.zero) overlays.Add(Overlay(mr.transform, mf.sharedMesh, mat, position - lift, f));
                }
                _byTarget[go] = overlays;
            }
            catch (Exception e)
            {
                if (Logged.Add("build")) Plugin.Log.LogWarning($"[Editor] selection highlight failed (logged once): {e.Message}");
                foreach (var o in overlays) if (o) UObject.Destroy(o);
                _failedTargets.Add(go);
            }
        }

        private static GameObject Overlay(Transform parent, Mesh mesh, Material mat, Vector3 position, Vector3 scale)
        {
            var o = new GameObject(OverlayName) { layer = 2 };
            o.transform.SetParent(parent, false);
            o.transform.localPosition = position;
            o.transform.localScale = scale;
            o.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = o.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            var mats = new Material[Math.Max(1, mesh.subMeshCount)];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
            return o;
        }

        // Local offset of FlatGap metres along a mesh's flat axis; zero for a mesh with volume.
        private static Vector3 FlatLiftFor(Vector3 extents, Vector3 lossy)
        {
            for (int axis = 0; axis < 3; axis++)
                if (Mathf.Abs(extents[axis] * lossy[axis]) < 1e-4f && Mathf.Abs(lossy[axis]) > 1e-4f)
                {
                    var lift = Vector3.zero;
                    lift[axis] = FlatGap / Mathf.Abs(lossy[axis]);
                    return lift;
                }
            return Vector3.zero;
        }

        // Local scale factor that grows a half-extent (local units) by Margin metres in the world.
        private static float Factor(float halfExtent, float lossy)
        {
            float world = Mathf.Abs(halfExtent * lossy);
            if (world < 1e-4f) return 1f; // flat axis: nothing to grow
            return Mathf.Min(MaxFactor, 1f + Margin / world);
        }

        public void Clear()
        {
            foreach (var list in _byTarget.Values)
                foreach (var o in list) if (o) UObject.Destroy(o);
            _byTarget.Clear();
        }

        public void Dispose()
        {
            Clear();
            if (_mat) UObject.Destroy(_mat);
            _mat = null;
        }

        private void Pulse()
        {
            if (!_mat || _byTarget.Count == 0) return;
            var col = Yellow;
            col.a = 0.22f + 0.13f * Mathf.Sin(Time.unscaledTime * 4f);
            if (_mat.HasProperty("_BaseColor")) _mat.SetColor("_BaseColor", col);
            if (_mat.HasProperty("_Color")) _mat.SetColor("_Color", col);
        }

        // A transparent unlit material: Sprites/Default blends by alpha out of the box; URP Unlit set to transparent otherwise.
        private Material Material()
        {
            if (_mat) return _mat;
            var sh = Shader.Find("Sprites/Default");
            if (sh != null && sh.isSupported)
            {
                _mat = new Material(sh) { name = OverlayName, renderQueue = 3100 };
            }
            else
            {
                sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null || !sh.isSupported)
                {
                    if (Logged.Add("shader")) Plugin.Log.LogWarning("[Editor] selection highlight: no transparent unlit shader found; no highlight");
                    return null;
                }
                var m = new Material(sh) { name = OverlayName };
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = 3100;
                _mat = m;
            }
            if (Logged.Add("mat")) Plugin.Log.LogInfo($"[Editor] selection highlight uses shader '{_mat.shader.name}'");
            return _mat;
        }
    }
}
