using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// Short on-screen messages (top centre), usable with or without the editor open: refusals to open, missing
    /// pieces after a build, save results. Its own overlay canvas survives scene loads. Every message is also logged.
    /// </summary>
    public sealed class Toast : MonoBehaviour
    {
        private const int MaxLines = 4;
        private static Toast _instance;
        private readonly List<(TextMeshProUGUI text, Image bg, float until)> _lines = new List<(TextMeshProUGUI, Image, float)>();
        private RectTransform _stack;

        /// <summary>The toast canvas, or null before the first toast (the HUD hider leaves it alone).</summary>
        internal static GameObject CanvasObject => _instance ? _instance.gameObject : null;

        /// <summary>Shows <paramref name="msg"/> for <paramref name="seconds"/> (unscaled time). Never throws.</summary>
        public static void Show(string msg, float seconds = 3)
        {
            if (string.IsNullOrEmpty(msg)) return;
            Plugin.Log.LogInfo("[Editor] toast: " + msg);
            try
            {
                if (!_instance) Create();
                _instance.Add(msg, seconds);
            }
            catch (Exception e) { UiKit.LogOnce("toastErr", $"[Editor] toast failed (logged once): {e.Message}"); }
        }

        private static void Create()
        {
            var go = new GameObject("MapEditorToastCanvas", typeof(Canvas), typeof(CanvasScaler));
            DontDestroyOnLoad(go);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = EditorCanvas.SortingOrder + 10;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _instance = go.AddComponent<Toast>();
            var stack = UiKit.Rect(go.transform, "Stack");
            UiKit.Anchor(stack, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -120), new Vector2(900, 0));
            var v = stack.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 6;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = false;
            v.childForceExpandHeight = false;
            stack.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _instance._stack = stack;
        }

        private void Add(string msg, float seconds)
        {
            while (_lines.Count >= MaxLines) Remove(0);
            var bg = UiKit.Panel(_stack, "Toast", new Color(UiKit.PanelColor.r, UiKit.PanelColor.g, UiKit.PanelColor.b, 0.95f));
            bg.raycastTarget = false;
            var h = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(18, 18, 8, 8);
            h.childControlWidth = true;
            h.childControlHeight = true;
            bg.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var stripe = UiKit.Panel(bg.transform, "Accent", UiKit.Accent);
            UiKit.Size(stripe.gameObject, 4, -1);
            var t = UiKit.Text(bg.transform, msg, 20, TextAlignmentOptions.MidlineLeft);
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Overflow;
            var le = UiKit.Size(t.gameObject, -1, -1);
            le.preferredWidth = Mathf.Min(840, t.GetPreferredValues(msg).x + 4);
            _lines.Add((t, bg, Time.unscaledTime + Mathf.Max(0.5f, seconds)));
        }

        private void Remove(int i)
        {
            if (_lines[i].bg) Destroy(_lines[i].bg.gameObject);
            _lines.RemoveAt(i);
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                var (text, bg, until) = _lines[i];
                if (!bg || now >= until) { Remove(i); continue; }
                float a = Mathf.Clamp01((until - now) / 0.4f); // fade out over the last 0.4 s
                var c = bg.color; c.a = 0.95f * a; bg.color = c;
                if (text) { var tc = text.color; tc.a = a; text.color = tc; }
            }
        }
    }
}
