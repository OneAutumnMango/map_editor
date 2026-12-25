using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor
{
    /// <summary>
    /// Highlight of the selected live piece (E7 polish). The game's own selection look (the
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
        public const string OverlayName = "MapEditorHighlight";
        public const float Margin = 0.03f; // metres per side (Sprites/Default and URP Unlit have no depth offset)
        private const float MaxFactor = 50f;
        private static readonly Color Yellow = new Color(1f, 0.76f, 0.18f, 1f); // #FFC22E

        private GameObject _target, _failedTarget;
        private readonly List<GameObject> _overlays = new List<GameObject>();
        private Material _mat;
        private bool _failed;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Highlights <paramref name="go"/> (null: none). Cheap when unchanged; call every frame.</summary>
        public void Set(GameObject go)
        {
            if (go == _target && (go == null || _overlays.Count == 0 || _overlays[0])) { Pulse(); return; }
            Clear();
            if (!go || _failed || go == _failedTarget) return; // a failed piece is not retried every frame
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
                    var o = new GameObject(OverlayName) { layer = 2 };
                    o.transform.SetParent(mr.transform, false);
                    var mb = mf.sharedMesh.bounds;
                    var ls = mr.transform.lossyScale;
                    var f = new Vector3(Factor(mb.extents.x, ls.x), Factor(mb.extents.y, ls.y), Factor(mb.extents.z, ls.z));
                    o.transform.localPosition = Vector3.Scale(mb.center, Vector3.one - f);
                    o.transform.localScale = f;
                    o.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var r = o.AddComponent<MeshRenderer>();
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    var mats = new Material[Math.Max(1, mf.sharedMesh.subMeshCount)];
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                    _overlays.Add(o);
                }
                _target = go;
                Pulse();
            }
            catch (Exception e)
            {
                if (Logged.Add("build")) Plugin.Log.LogWarning($"[Editor] selection highlight failed (logged once): {e.Message}");
                Clear();
                _failedTarget = go;
            }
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
            foreach (var o in _overlays) if (o) UObject.Destroy(o);
            _overlays.Clear();
            _target = null;
        }

        public void Dispose()
        {
            Clear();
            if (_mat) UObject.Destroy(_mat);
            _mat = null;
        }

        private void Pulse()
        {
            if (!_mat || _overlays.Count == 0) return;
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
