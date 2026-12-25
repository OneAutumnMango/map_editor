using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor
{
    /// <summary>
    /// Unity-style scale handles (E8, <see cref="CursorMode.Scale"/>): three arrows with cube tips along the piece's
    /// local axes (red, green, blue by the pose-frame axis each one points along) and a centre cube for uniform scale,
    /// at the piece's visual centre and a constant size on screen. Drawn on top of everything (ZTest Always where the
    /// shader allows it), layer 2, no colliders: the picker and the snaps never hit it, and thumbnails (rendered from
    /// clones far away) never show it. Hit tests are done in screen space (<see cref="HitTest"/>).
    /// </summary>
    internal sealed class ScaleGizmo
    {
        public const int None = -1, Uniform = 3;
        public const float ScreenFraction = 0.16f;  // arrow length as a fraction of the camera distance (×FOV)
        public const float HitPixels = 12f;

        private static readonly Color[] AxisColors = { new Color(0.95f, 0.2f, 0.2f), new Color(0.3f, 0.9f, 0.3f), new Color(0.25f, 0.5f, 1f) };
        private static readonly Color HoverColor = new Color(1f, 0.76f, 0.18f); // editor accent #FFC22E
        private static readonly Color UniformColor = new Color(0.9f, 0.9f, 0.9f);

        private GameObject _root;
        private readonly Transform[] _shafts = new Transform[3], _tips = new Transform[3];
        private Transform _centre;
        private readonly Material[] _mats = new Material[4];
        private readonly List<Material> _owned = new List<Material>();
        private readonly Color[] _base = new Color[4];
        private int _shownHover = -2;

        // Last layout, for hit tests.
        private Vector3 _c;
        private readonly Vector3[] _dirs = new Vector3[3];
        private float _len;
        private bool _visible;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public bool Visible => _visible;
        public Vector3 Centre => _c;
        public float Length => _len;

        /// <summary>
        /// Shows the handles at <paramref name="centre"/> along <paramref name="axes"/> (unit world directions of the
        /// object's local X, Y, Z). <paramref name="colorAxis"/>[k]: which colour (0 red, 1 green, 2 blue) handle k gets.
        /// <paramref name="highlight"/>: the hovered or dragged handle.
        /// </summary>
        public void Show(Vector3 centre, Vector3[] axes, int[] colorAxis, Camera cam, int highlight)
        {
            if (!_root && !Build()) return;
            float dist = cam ? Vector3.Distance(cam.transform.position, centre) : 20f;
            float fov = cam ? Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) : 0.6f;
            _len = Mathf.Max(0.3f, dist * fov * ScreenFraction * 2f);
            _c = centre;
            for (int k = 0; k < 3; k++)
            {
                var d = axes[k].sqrMagnitude > 1e-8f ? axes[k].normalized : Vector3.up;
                _dirs[k] = d;
                float thick = _len * 0.035f, tip = _len * 0.14f;
                var rot = Quaternion.FromToRotation(Vector3.up, d);
                _shafts[k].SetPositionAndRotation(centre + d * (_len * 0.5f), rot);
                _shafts[k].localScale = new Vector3(thick, _len * 0.5f, thick); // cylinder: height 2 × scale.y
                _tips[k].SetPositionAndRotation(centre + d * _len, rot);
                _tips[k].localScale = Vector3.one * tip;
                var col = AxisColors[Mathf.Clamp(colorAxis != null ? colorAxis[k] : k, 0, 2)];
                if (_base[k] != col) { _base[k] = col; _shownHover = -2; }
            }
            _centre.position = centre;
            _centre.rotation = Quaternion.LookRotation(_dirs[2], _dirs[1]);
            _centre.localScale = Vector3.one * (_len * 0.16f);
            if (highlight != _shownHover)
            {
                _shownHover = highlight;
                for (int k = 0; k < 4; k++) SetColor(_mats[k], k == highlight ? HoverColor : _base[k]);
            }
            if (!_root.activeSelf) _root.SetActive(true);
            _visible = true;
        }

        public void Hide()
        {
            _visible = false;
            if (_root && _root.activeSelf) _root.SetActive(false);
        }

        /// <summary>The handle under <paramref name="mouse"/> (pixels): 0..2 an axis, <see cref="Uniform"/> the centre, <see cref="None"/>.</summary>
        public int HitTest(Vector2 mouse, Camera cam)
        {
            if (!_visible || !cam) return None;
            var sc = cam.WorldToScreenPoint(_c);
            if (sc.z <= 0f) return None;
            var c2 = new Vector2(sc.x, sc.y);
            int best = None;
            float bestD = HitPixels;
            if ((mouse - c2).magnitude <= HitPixels * 1.3f) return Uniform;
            for (int k = 0; k < 3; k++)
            {
                var st = cam.WorldToScreenPoint(_c + _dirs[k] * _len);
                if (st.z <= 0f) continue;
                var t2 = new Vector2(st.x, st.y);
                float d = Mathf.Min(SegmentDistance(mouse, c2 + (t2 - c2) * 0.15f, t2), (mouse - t2).magnitude * 0.8f);
                if (d < bestD) { bestD = d; best = k; }
            }
            return best;
        }

        /// <summary>
        /// Parameter along the axis line (<see cref="Centre"/>, <paramref name="dir"/>) of the point closest to the
        /// mouse ray (metres from the centre). Null when the ray is parallel to the axis.
        /// </summary>
        public static float? AxisParam(Ray ray, Vector3 origin, Vector3 dir)
        {
            // Closest points of two lines: p = origin + dir t, q = ray.origin + ray.direction u.
            var w = origin - ray.origin;
            float a = Vector3.Dot(dir, dir), b = Vector3.Dot(dir, ray.direction), c = Vector3.Dot(ray.direction, ray.direction);
            float d = Vector3.Dot(dir, w), e = Vector3.Dot(ray.direction, w);
            float den = a * c - b * b;
            if (Mathf.Abs(den) < 1e-6f) return null;
            return (b * e - c * d) / den;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        private bool Build()
        {
            try
            {
                _root = new GameObject("MapEditorScaleGizmo") { layer = 2 };
                for (int k = 0; k < 4; k++)
                {
                    _base[k] = k < 3 ? AxisColors[k] : UniformColor;
                    _mats[k] = MakeMaterial(_base[k]);
                }
                for (int k = 0; k < 3; k++)
                {
                    _shafts[k] = Part(PrimitiveType.Cylinder, _mats[k], "Shaft" + k);
                    _tips[k] = Part(PrimitiveType.Cube, _mats[k], "Tip" + k);
                }
                _centre = Part(PrimitiveType.Cube, _mats[3], "Uniform");
                _root.SetActive(false);
                return true;
            }
            catch (Exception e)
            {
                if (Logged.Add("build")) Plugin.Log.LogWarning($"[Editor] scale handles unavailable (logged once): {e}");
                Dispose();
                return false;
            }
        }

        private Transform Part(PrimitiveType type, Material mat, string name)
        {
            var p = GameObject.CreatePrimitive(type);
            p.name = name;
            foreach (var c in p.GetComponents<Collider>()) UObject.Destroy(c);
            p.layer = 2;
            p.transform.SetParent(_root.transform, false);
            var r = p.GetComponent<Renderer>();
            if (r)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (mat) r.sharedMaterial = mat;
            }
            return p.transform;
        }

        // Hidden/Internal-Colored draws on top (ZTest Always) and runs in URP as an unlit pass; else a plain unlit shader.
        private Material MakeMaterial(Color color)
        {
            Material m = null;
            var sh = Shader.Find("Hidden/Internal-Colored");
            if (sh != null && sh.isSupported)
            {
                m = new Material(sh) { name = "MapEditorScaleGizmo" };
                m.SetInt("_ZTest", (int)CompareFunction.Always);
                m.SetInt("_ZWrite", 0);
                m.SetInt("_Cull", (int)CullMode.Off);
                m.renderQueue = 4000;
                if (Logged.Add("shader")) Plugin.Log.LogInfo("[Editor] scale handles use 'Hidden/Internal-Colored' (drawn on top)");
            }
            else
            {
                foreach (var name in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
                {
                    sh = Shader.Find(name);
                    if (sh == null || !sh.isSupported) continue;
                    m = new Material(sh) { name = "MapEditorScaleGizmo", renderQueue = 4000 };
                    if (Logged.Add("shader")) Plugin.Log.LogInfo($"[Editor] scale handles use '{name}'");
                    break;
                }
            }
            if (m == null) return null;
            SetColor(m, color);
            _owned.Add(m);
            return m;
        }

        private static void SetColor(Material m, Color c)
        {
            if (!m) return;
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        public void Dispose()
        {
            if (_root) UObject.Destroy(_root);
            _root = null;
            foreach (var m in _owned) if (m) UObject.Destroy(m);
            _owned.Clear();
            _visible = false;
        }
    }
}
