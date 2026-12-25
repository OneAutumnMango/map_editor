using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor
{
    /// <summary>
    /// Unity-style scale handles (E8, <see cref="CursorMode.Scale"/>): three arrows with square tips along the piece's
    /// local axes (red, green, blue by the pose-frame axis each one points along) and a centre square for uniform
    /// scale. Drawn in screen space on their own Screen Space Overlay canvas (just under the editor panels), so they
    /// are always on top of the level, whatever the render pipeline does with depth: the 3D version with
    /// Hidden/Internal-Colored did not render in URP (in-game test of 22b03e1). An axis perpendicular to the view is
    /// <see cref="AxisPixels"/> long; axes towards the camera are foreshortened as in Unity. No raycast target and no
    /// colliders: the picker, the snaps and thumbnails never see them. Hit tests are in screen space
    /// (<see cref="HitTest"/>).
    /// </summary>
    internal sealed class ScaleGizmo
    {
        public const int None = -1, Uniform = 3;
        public const float AxisPixels = 110f;   // at 1080 p; scaled with the screen height
        public const float HitPixels = 14f;
        public const int SortingOrder = UI.EditorCanvas.SortingOrder - 1; // under the editor panels

        private static readonly Color[] AxisColors = { new Color(0.95f, 0.22f, 0.22f), new Color(0.3f, 0.88f, 0.3f), new Color(0.25f, 0.5f, 1f) };
        private static readonly Color HoverColor = new Color(1f, 0.76f, 0.18f); // editor accent #FFC22E
        private static readonly Color UniformColor = new Color(0.92f, 0.92f, 0.92f);
        private static readonly Color Shadow = new Color(0f, 0f, 0f, 0.6f);

        private GameObject _root;
        private RectTransform _rootRect;
        private readonly Image[] _shaft = new Image[3], _tip = new Image[3], _shaftBg = new Image[3], _tipBg = new Image[3];
        private Image _centre, _centreBg;

        // Last layout, for hit tests and the scale drag.
        private Vector3 _c;
        private readonly Vector3[] _dirs = new Vector3[3];
        private float _len;
        private bool _visible;
        private bool _loggedSize;
        private bool _buildFailed; // latched: a failed Build is not retried every frame
        private readonly int[] _order = new int[3];
        private readonly float[] _depth = new float[3];
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public bool Visible => _visible;
        public Vector3 Centre => _c;
        /// <summary>World length of an arrow (the length that shows as <see cref="AxisPixels"/> perpendicular to the view).</summary>
        public float Length => _len;

        private static float PixelScale => Mathf.Clamp(Screen.height / 1080f, 0.75f, 2.5f);

        /// <summary>
        /// Shows the handles at <paramref name="centre"/> along <paramref name="axes"/> (world directions of the object's
        /// local X, Y, Z). <paramref name="colorAxis"/>[k]: the colour (0 red, 1 green, 2 blue) of handle k.
        /// <paramref name="highlight"/>: the hovered or dragged handle (brightened).
        /// </summary>
        public void Show(Vector3 centre, Vector3[] axes, int[] colorAxis, Camera cam, int highlight)
        {
            if (!cam) { Hide(); return; }
            if (!_root && (_buildFailed || !Build())) return;
            var sc = cam.WorldToScreenPoint(centre);
            if (sc.z <= 0.05f) { Hide(); return; } // behind the camera
            float px = AxisPixels * PixelScale;
            float dist = sc.z;
            float worldPerPixel = cam.orthographic ? cam.orthographicSize * 2f / Screen.height
                                                   : dist * 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
            _len = px * worldPerPixel;
            _c = centre;
            var c2 = new Vector2(sc.x, sc.y);
            float thick = 7f * PixelScale, tip = 17f * PixelScale, mid = 19f * PixelScale, border = 2f * PixelScale;

            // Draw the axis farthest from the camera first, so the nearest one is on top.
            var order = _order;
            var depth = _depth;
            for (int k = 0; k < 3; k++)
            {
                order[k] = k;
                _dirs[k] = axes[k].sqrMagnitude > 1e-8f ? axes[k].normalized : Vector3.up;
                depth[k] = cam.WorldToScreenPoint(centre + _dirs[k] * _len).z;
            }
            // Farthest first (3 elements: a manual sort, no allocation).
            if (depth[order[0]] < depth[order[1]]) (order[0], order[1]) = (order[1], order[0]);
            if (depth[order[1]] < depth[order[2]]) (order[1], order[2]) = (order[2], order[1]);
            if (depth[order[0]] < depth[order[1]]) (order[0], order[1]) = (order[1], order[0]);
            for (int n = 0; n < 3; n++)
            {
                int k = order[n];
                var st = cam.WorldToScreenPoint(centre + _dirs[k] * _len);
                var t2 = new Vector2(st.x, st.y);
                var col = AxisColors[Mathf.Clamp(colorAxis != null ? colorAxis[k] : k, 0, 2)];
                if (k == highlight) col = HoverColor;
                bool on = st.z > 0.05f;
                Line(_shaftBg[k], c2, t2, thick + border * 2f, Shadow, on);
                Line(_shaft[k], c2, t2, thick, col, on);
                Square(_tipBg[k], t2, tip + border * 2f, Shadow, on);
                Square(_tip[k], t2, tip, col, on);
                _shaftBg[k].transform.SetSiblingIndex(n * 4);
                _shaft[k].transform.SetSiblingIndex(n * 4 + 1);
                _tipBg[k].transform.SetSiblingIndex(n * 4 + 2);
                _tip[k].transform.SetSiblingIndex(n * 4 + 3);
            }
            Square(_centreBg, c2, mid + border * 2f, Shadow, true);
            Square(_centre, c2, mid, highlight == Uniform ? HoverColor : UniformColor, true);
            _centreBg.transform.SetAsLastSibling();
            _centre.transform.SetAsLastSibling();
            if (!_root.activeSelf) _root.SetActive(true);
            _visible = true;
            if (!_loggedSize)
            {
                _loggedSize = true;
                Plugin.Log.LogInfo($"[Editor] scale handles: screen overlay, {px:0} px arrows = {_len:0.00} m at a camera distance of {dist:0.0} m");
            }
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
            float hit = HitPixels * PixelScale;
            if ((mouse - c2).magnitude <= hit) return Uniform;
            int best = None;
            float bestD = hit;
            for (int k = 0; k < 3; k++)
            {
                var st = cam.WorldToScreenPoint(_c + _dirs[k] * _len);
                if (st.z <= 0f) continue;
                var t2 = new Vector2(st.x, st.y);
                float d = Mathf.Min(SegmentDistance(mouse, c2 + (t2 - c2) * 0.2f, t2), (mouse - t2).magnitude * 0.8f);
                if (d < bestD) { bestD = d; best = k; }
            }
            return best;
        }

        /// <summary>
        /// Parameter along the axis line (<paramref name="origin"/>, <paramref name="dir"/>) of the point closest to the
        /// mouse ray (metres from the origin). Null when the ray is parallel to the axis.
        /// </summary>
        public static float? AxisParam(Ray ray, Vector3 origin, Vector3 dir)
        {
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

        private static void Line(Image img, Vector2 from, Vector2 to, float width, Color col, bool on)
        {
            var d = to - from;
            img.enabled = on && d.sqrMagnitude > 1f;
            if (!img.enabled) return;
            var rt = img.rectTransform;
            rt.anchoredPosition = from;
            rt.sizeDelta = new Vector2(d.magnitude, width);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            img.color = col;
        }

        private static void Square(Image img, Vector2 at, float size, Color col, bool on)
        {
            img.enabled = on;
            if (!on) return;
            var rt = img.rectTransform;
            rt.anchoredPosition = at;
            rt.sizeDelta = new Vector2(size, size);
            rt.localRotation = Quaternion.identity;
            img.color = col;
        }

        private bool Build()
        {
            try
            {
                _root = new GameObject("MapEditorScaleGizmo", typeof(RectTransform), typeof(Canvas));
                UObject.DontDestroyOnLoad(_root);
                var canvas = _root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = SortingOrder;
                _rootRect = (RectTransform)_root.transform;
                for (int k = 0; k < 3; k++)
                {
                    _shaftBg[k] = Make("ShaftShadow" + k, new Vector2(0f, 0.5f));
                    _shaft[k] = Make("Shaft" + k, new Vector2(0f, 0.5f));
                    _tipBg[k] = Make("TipShadow" + k, new Vector2(0.5f, 0.5f));
                    _tip[k] = Make("Tip" + k, new Vector2(0.5f, 0.5f));
                }
                _centreBg = Make("UniformShadow", new Vector2(0.5f, 0.5f));
                _centre = Make("Uniform", new Vector2(0.5f, 0.5f));
                _root.SetActive(false);
                return true;
            }
            catch (System.Exception e)
            {
                if (Logged.Add("build")) Plugin.Log.LogWarning($"[Editor] scale handles unavailable (logged once): {e}");
                Dispose();
                _buildFailed = true;
                return false;
            }
        }

        // Anchored at the screen's bottom-left: anchoredPosition is in screen pixels (overlay canvas, scale factor 1).
        private Image Make(string name, Vector2 pivot)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(_rootRect, false);
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = pivot;
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            return img;
        }

        public void Dispose()
        {
            if (_root) UObject.Destroy(_root);
            _root = null;
            _visible = false;
        }
    }
}
