using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using TMPro;
using UI.Inputs;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// Factory helpers for the editor UI (uGUI + TMP built from code, spike §3 and §8 option (b)). Game assets are
    /// reused where they exist: the obstacle selection font (<c>InGameMenu.obstacleSelectionLabel.font</c>), the
    /// obstacle card prefab's colours (<c>InGameMenu.obstacleSelectionElementPrefab</c>), and the key icons
    /// (<c>InputDeviceManager.GetIcon</c>). Each reuse is wrapped in try/catch with a plain fallback and logged once.
    /// </summary>
    public static class UiKit
    {
        // ---- theme (dark translucent panels with the card's warm accent, like the game's placement screens) ----
        public static Color PanelColor = new Color(0.06f, 0.07f, 0.13f, 0.97f);
        public static Color SubPanelColor = new Color(0.12f, 0.13f, 0.22f, 0.95f);
        public static Color FieldColor = new Color(0.02f, 0.02f, 0.05f, 0.85f);
        public static Color ButtonColor = new Color(0.20f, 0.22f, 0.36f, 1f);
        public static Color Accent = new Color(1f, 0.76f, 0.18f, 1f);
        public static Color TextColor = new Color(0.96f, 0.96f, 1f, 1f);
        public static Color DimText = new Color(0.70f, 0.72f, 0.82f, 1f);
        public static Color Danger = new Color(0.85f, 0.25f, 0.25f, 1f);

        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static TMP_FontAsset _font;
        private static bool _fontResolved;

        public static void LogOnce(string key, string msg, bool warning = true)
        {
            if (!Logged.Add(key)) return;
            if (warning) Plugin.Log.LogWarning(msg); else Plugin.Log.LogInfo(msg);
        }

        // ------------------------------------------------------------ font

        /// <summary>The game's obstacle selection font; TMP's default font asset; any loaded font asset.</summary>
        public static TMP_FontAsset Font
        {
            get
            {
                if (_fontResolved && _font) return _font;
                _fontResolved = true;
                try
                {
                    var gm = GameManager.instance;
                    var label = gm && gm.inGameMenu ? gm.inGameMenu.obstacleSelectionLabel : null;
                    if (label && label.font) { _font = label.font; LogOnce("font", $"[Editor] UI font: the game's '{_font.name}'", false); return _font; }
                }
                catch (Exception e) { LogOnce("fontErr", $"[Editor] game UI font unavailable (logged once): {e.Message}"); }
                try
                {
                    _font = TMP_Settings.defaultFontAsset;
                    if (!_font) _font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault();
                }
                catch (Exception e) { LogOnce("fontErr2", $"[Editor] no TMP font found (logged once): {e.Message}"); }
                LogOnce("fontFallback", $"[Editor] UI font: fallback '{(_font ? _font.name : "none")}' (the game's obstacle font is not loaded)");
                _fontResolved = false; // try the game font again next time (e.g. once a race is loaded)
                return _font;
            }
        }

        // ------------------------------------------------------------ layout primitives

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static Image Panel(Transform parent, string name, Color color)
        {
            var rt = Rect(parent, name);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static void Anchor(RectTransform rt, Vector2 min, Vector2 max, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        public static void Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static HorizontalLayoutGroup Row(Transform parent, string name, float height, float spacing = 6)
        {
            var rt = Rect(parent, name);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            Size(rt.gameObject, -1, height);
            return h;
        }

        public static VerticalLayoutGroup Column(GameObject go, float spacing = 6, int pad = 8)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(pad, pad, pad, pad);
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return v;
        }

        /// <summary>Layout size; -1 leaves a dimension free. <paramref name="flex"/> &gt; 0 takes the remaining width.</summary>
        public static LayoutElement Size(GameObject go, float width, float height, float flex = 0)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (width >= 0) { le.preferredWidth = width; le.minWidth = width; }
            if (height >= 0) { le.preferredHeight = height; le.minHeight = height; }
            if (flex > 0) le.flexibleWidth = flex;
            return le;
        }

        // ------------------------------------------------------------ widgets

        /// <summary>Width a single-line label needs in the UI font, plus <paramref name="pad"/>.</summary>
        /// TMP can report 0 for an object that has not been laid out yet, so a per-character estimate is the floor
        /// (fix round 2: labels overlapped their neighbours at 1456x819).
        public static float LabelWidth(TextMeshProUGUI t, string text, float pad = 8)
        {
            float measured = 0;
            try { measured = t.GetPreferredValues(text, 10000, 1000).x; } catch { }
            float estimate = text.Length * t.fontSize * (t.fontStyle.HasFlag(FontStyles.Bold) ? 0.68f : 0.6f);
            return Mathf.Ceil(Mathf.Max(measured, estimate)) + pad;
        }

        public static TextMeshProUGUI Text(Transform parent, string text, float size = 18, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, Color? color = null)
        {
            var rt = Rect(parent, "Text");
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var f = Font;
            if (f) t.font = f;
            t.richText = false; // names from shared maps end up in labels and toasts; markup is opt-in
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = color ?? TextColor;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return t;
        }

        public static Button Button(Transform parent, string label, Action onClick, float width = -1, float height = 30, float fontSize = 17)
        {
            var img = Panel(parent, "Button " + label, ButtonColor);
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            cb.selectedColor = Color.white;
            b.colors = cb;
            NoNav(b);
            var t = Text(img.transform, label, fontSize, TextAlignmentOptions.Center);
            Stretch(t.rectTransform, 6, 6, 0, 0);
            if (onClick != null) b.onClick.AddListener(() => Safe("button " + label, onClick));
            if (width > 0 && label.IndexOf('<') < 0) width = Mathf.Max(width, LabelWidth(t, label, 16)); // never truncate a label
            Size(img.gameObject, width, height);
            return b;
        }

        /// <summary>A button whose fill shows an on/off state (accent when on).</summary>
        public static void SetOn(Button b, bool on)
        {
            if (!b) return;
            var img = b.targetGraphic as Image;
            if (img) img.color = on ? Accent : ButtonColor;
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            if (t) t.color = on ? new Color(0.1f, 0.08f, 0.02f, 1f) : TextColor;
        }

        public static TMP_InputField Input(Transform parent, string placeholder, Action<string> onEndEdit, float width = -1, float height = 30,
                                           TMP_InputField.ContentType type = TMP_InputField.ContentType.Standard)
        {
            var bg = Panel(parent, "Input " + placeholder, FieldColor);
            Size(bg.gameObject, width, height, width < 0 ? 1 : 0);
            var area = Rect(bg.transform, "Text Area");
            Stretch(area, 8, 8, 2, 2);
            area.gameObject.AddComponent<RectMask2D>();
            var ph = Text(area, placeholder, 16, TextAlignmentOptions.MidlineLeft, new Color(1, 1, 1, 0.35f));
            ph.fontStyle = FontStyles.Italic;
            Stretch(ph.rectTransform);
            var txt = Text(area, "", 16);
            txt.overflowMode = TextOverflowModes.Overflow;
            Stretch(txt.rectTransform);
            var f = bg.gameObject.AddComponent<TMP_InputField>();
            f.textViewport = area;
            f.textComponent = txt;
            f.placeholder = ph;
            f.targetGraphic = bg;
            f.richText = false;
            f.contentType = type;
            f.caretColor = Accent;
            f.customCaretColor = true;
            f.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
            f.onFocusSelectAll = true;
            f.restoreOriginalTextOnEscape = true;
            NoNav(f);
            var ft = Font;
            if (ft) f.fontAsset = ft;
            if (onEndEdit != null) f.onEndEdit.AddListener(s => Safe("field " + placeholder, () => onEndEdit(s)));
            // TMP builds the caret and selection highlight in OnEnable, which ran before textComponent was set.
            f.enabled = false;
            f.enabled = true;
            return f;
        }

        /// <summary>Sets the text without firing events, unless the field is being edited.</summary>
        public static void SetField(TMP_InputField f, string text)
        {
            if (!f || f.isFocused) return;
            if (f.text != text) f.SetTextWithoutNotify(text ?? "");
        }

        /// <summary>
        /// A label, a slider and its value, which can also be typed, as one row. <paramref name="onChanged"/> gets the value
        /// in steps of 0.01.
        /// <paramref name="onBegin"/> comes before the first change of a press or drag, <paramref name="onEnd"/> after
        /// the last one (also when the slider is hidden during it). <paramref name="onReset"/>: a middle click on the
        /// name or the track.
        /// </summary>
        public static Slider Slider(Transform parent, string label, float min, float max, Action<float> onChanged, Action onBegin, Action onEnd, Action onReset = null)
        {
            var row = Row(parent, "Slider " + label, 26, 8).transform;
            var name = Text(row, label, 15, TextAlignmentOptions.MidlineLeft, DimText);
            Size(name.gameObject, 120, -1);
            if (onReset != null)
            {
                name.raycastTarget = true;
                row.gameObject.AddComponent<MiddleClick>().Clicked = () => Safe("reset " + label, onReset);
            }

            var hit = Panel(row, "Track", new Color(0, 0, 0, 0.001f)); // the whole height can be pressed
            Size(hit.gameObject, -1, -1, 1);
            var press = hit.gameObject.AddComponent<SliderPress>(); // before the Slider, whose press already changes the value
            var middle = new Vector2(0.5f, 0.5f);
            var bar = Panel(hit.transform, "Bar", FieldColor);
            Anchor(bar.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 0.5f), middle, Vector2.zero, new Vector2(0, 8));
            var fill = Panel(bar.transform, "Fill", ButtonColor);
            Stretch(fill.rectTransform);
            const float handleWidth = 14;
            var area = Rect(hit.transform, "Handle Area");
            Stretch(area, handleWidth / 2, handleWidth / 2, 2, 2);
            var handle = Panel(area, "Handle", Accent);
            handle.rectTransform.sizeDelta = new Vector2(handleWidth, 0);

            var s = hit.gameObject.AddComponent<Slider>();
            NoNav(s);
            s.targetGraphic = handle;
            s.fillRect = fill.rectTransform;
            s.handleRect = handle.rectTransform;
            s.minValue = min;
            s.maxValue = max;

            press.Value = Input(row, label, text =>
            {
                // Left as shown (also a base value merely clicked into): nothing to change.
                if (text == press.Shown) return;
                string number = text.Replace("base", "").Trim().Replace(',', '.');
                if (float.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var typed)
                    && !float.IsNaN(typed))
                {
                    typed = Mathf.Clamp((float)Math.Round(typed, 2), min, max);
                    SetSlider(s, typed);
                    onChanged?.Invoke(typed);
                }
                press.Value.SetTextWithoutNotify(press.Shown);
            }, 88, 26);
            press.Value.textComponent.alignment = TextAlignmentOptions.MidlineRight;
            press.Value.textComponent.fontSize = 15;
            press.Began = onBegin;
            press.Ended = onEnd;
            s.onValueChanged.AddListener(v => Safe("slider " + label, () =>
            {
                v = Mathf.Clamp((float)Math.Round(v, 2), min, max);
                SetSlider(s, v);
                onChanged?.Invoke(v);
            }));
            return s;
        }

        /// <summary>Shows a value without firing events. <paramref name="inherited"/>: marked as the base's.</summary>
        public static void SetSlider(Slider s, float value, bool inherited = false)
        {
            s.SetValueWithoutNotify(value); // clamped; the text shows the real one
            var press = s.GetComponent<SliderPress>();
            press.Shown = value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + (inherited ? " base" : "");
            SetField(press.Value, press.Shown);
            press.Value.textComponent.color = inherited ? DimText : TextColor;
        }

        public static TMP_Dropdown Dropdown(Transform parent, string name, Action<int> onChanged, float width = -1, float height = 30)
        {
            GameObject go;
            try { go = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources()); }
            catch (Exception e)
            {
                LogOnce("dropdown", $"[Editor] TMP dropdown unavailable (logged once): {e.Message}");
                return null;
            }
            go.name = "Dropdown " + name;
            go.transform.SetParent(parent, false);
            Size(go, width, height, width < 0 ? 1 : 0);
            var dd = go.GetComponent<TMP_Dropdown>();
            NoNav(dd);
            var f = Font;
            foreach (var t in go.GetComponentsInChildren<TMP_Text>(true))
            {
                if (f) t.font = f;
                t.richText = false; // the item template too: options hold map names
                t.color = TextColor;
                t.fontSize = 16;
                t.enableWordWrapping = false; // a long map name ends in "..." instead of crowding the next item
                t.overflowMode = TextOverflowModes.Ellipsis;
            }
            foreach (var img in go.GetComponentsInChildren<Image>(true))
            {
                if (img.gameObject == go) img.color = ButtonColor;
                else if (img.name == "Template") img.color = SubPanelColor;
                else if (img.name == "Handle") img.color = Accent;
            }
            StyleDropdown(dd);
            // The default caption is 13 px shorter than the box: in a 30 px one the line does not fit, and an ellipsis
            // overflow then draws nothing.
            if (dd.captionText)
            {
                var caption = dd.captionText.rectTransform;
                caption.offsetMin = new Vector2(caption.offsetMin.x, 0);
                caption.offsetMax = new Vector2(caption.offsetMax.x, 0);
            }
            if (onChanged != null) dd.onValueChanged.AddListener(i => Safe("dropdown " + name, () => onChanged(i)));
            return dd;
        }

        /// <summary>Makes the opened list <paramref name="extra"/> wider than the dropdown, to the right.</summary>
        public static void WidenList(TMP_Dropdown dd, float extra)
        {
            if (!dd || !dd.template) return;
            var t = dd.template;
            t.pivot = new Vector2(0f, t.pivot.y);
            t.anchoredPosition = new Vector2(0f, t.anchoredPosition.y);
            t.sizeDelta = new Vector2(extra, t.sizeDelta.y);
        }

        private const float ItemHeight = 32;

        // A visible arrow; tall items; the hovered item lit, the current one filled with the accent (dark text).
        private static void StyleDropdown(TMP_Dropdown dd)
        {
            var old = dd.transform.Find("Arrow") as RectTransform;
            if (old)
            {
                old.GetComponent<Image>().enabled = false;
                var arrow = Arrow(old, 14, ArrowDown, Accent);
                Anchor(arrow, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(14, 14));
            }
            var tmpl = dd.template;
            if (!tmpl) return;
            tmpl.sizeDelta = new Vector2(tmpl.sizeDelta.x, 9 * ItemHeight + 4); // longer lists scroll
            var scroll = tmpl.GetComponent<ScrollRect>();
            if (scroll) scroll.scrollSensitivity = ItemHeight;
            var toggle = tmpl.GetComponentInChildren<Toggle>(true);
            if (!toggle) return;
            var item = (RectTransform)toggle.transform;
            var content = (RectTransform)item.parent;
            item.sizeDelta = new Vector2(item.sizeDelta.x, ItemHeight);
            content.sizeDelta = new Vector2(content.sizeDelta.x, ItemHeight + 4);
            if (toggle.targetGraphic) toggle.targetGraphic.color = Color.white; // the state colours below are the fill
            var cb = toggle.colors;
            cb.normalColor = new Color(0.14f, 0.15f, 0.26f, 1f);
            cb.highlightedColor = cb.selectedColor = cb.pressedColor = new Color(0.42f, 0.46f, 0.75f, 1f);
            cb.colorMultiplier = 1;
            toggle.colors = cb;
            if (toggle.graphic is Image check) // shown only on the current item
            {
                check.color = Accent;
                Stretch(check.rectTransform, 2, 2, 1, 1);
            }
            toggle.gameObject.AddComponent<DropdownItemStyle>();
        }

        /// <summary>Vertical ScrollRect with a masked viewport; children go in the returned content.</summary>
        public static RectTransform Scroll(Transform parent, string name, out ScrollRect scroll, float sensitivity = 30)
        {
            var bg = Panel(parent, name, new Color(0, 0, 0, 0.25f));
            scroll = bg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = sensitivity;
            var vp = Rect(bg.transform, "Viewport");
            Stretch(vp, 2, 2, 2, 2);
            vp.gameObject.AddComponent<RectMask2D>();
            var vpImg = vp.gameObject.AddComponent<Image>(); // receives drags / wheel between items
            vpImg.color = new Color(0, 0, 0, 0.001f);
            var content = Rect(vp, "Content");
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var fit = content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = vp;
            scroll.content = content;
            return content;
        }

        public static void NoNav(Selectable s)
        {
            if (!s) return;
            var n = s.navigation;
            n.mode = Navigation.Mode.None;
            s.navigation = n;
        }

        public static void Safe(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] UI {what} failed: {e}"); }
        }

        // ------------------------------------------------------------ arrows

        public const float ArrowRight = 0, ArrowUp = 90, ArrowDown = -90;
        private static Sprite _triangle;

        private static Sprite _star;

        /// <summary>A five-pointed star centred in <paramref name="parent"/>; drawn here like the arrows.</summary>
        public static Image Star(Transform parent, float size)
        {
            var img = Panel(parent, "Star", TextColor);
            img.raycastTarget = false;
            img.sprite = StarSprite();
            img.type = Image.Type.Simple;
            Anchor(img.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size, size));
            return img;
        }

        private static Sprite StarSprite()
        {
            if (_star) return _star;
            const int n = 32;
            var points = new Vector2[10]; // outer and inner corners, from the top
            for (int i = 0; i < 10; i++)
            {
                float a = (90 + i * 36) * Mathf.Deg2Rad, r = i % 2 == 0 ? 15.5f : 6.5f;
                points[i] = new Vector2(n / 2f + r * Mathf.Cos(a), n / 2f - 1 + r * Mathf.Sin(a));
            }
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int inside = 0; // of 4x4 samples, for a smooth edge
                    for (int s = 0; s < 16; s++)
                    {
                        float sx = x + (s % 4 + 0.5f) / 4f, sy = y + (s / 4 + 0.5f) / 4f;
                        bool hit = false;
                        for (int i = 0, j = 9; i < 10; j = i++)
                            if (points[i].y > sy != points[j].y > sy && sx < points[i].x + (sy - points[i].y) / (points[j].y - points[i].y) * (points[j].x - points[i].x)) hit = !hit;
                        if (hit) inside++;
                    }
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(inside * 255 / 16));
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            _star = Sprite.Create(tex, new UnityEngine.Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _star.hideFlags = HideFlags.HideAndDontSave;
            return _star;
        }

        // Drawn here: the game's font has no triangle glyphs (they showed as boxes).
        private static Sprite Triangle()
        {
            if (_triangle) return _triangle;
            try
            {
                const int n = 32;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        // Right-pointing: the half height shrinks from the left edge (x = 4) to the tip (x = 28).
                        float half = 14f * (28f - (x + 0.5f)) / 24f;
                        float cover = x < 4 ? 0f : Mathf.Clamp01(half - Mathf.Abs(y + 0.5f - n / 2f) + 0.5f);
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(cover * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply();
                _triangle = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
                _triangle.hideFlags = HideFlags.HideAndDontSave;
            }
            catch (Exception e) { LogOnce("triangle", $"[Editor] drawing the arrow failed, using '>' (logged once): {e.Message}"); }
            return _triangle;
        }

        /// <summary>A triangle of <paramref name="size"/> turned to <paramref name="angle"/> (<see cref="ArrowRight"/>, ...).</summary>
        public static RectTransform Arrow(Transform parent, float size, float angle, Color color)
        {
            var sprite = Triangle();
            RectTransform rt;
            if (sprite)
            {
                var img = Panel(parent, "Arrow", color);
                img.sprite = sprite;
                img.raycastTarget = false;
                rt = img.rectTransform;
            }
            else rt = Text(parent, ">", size * 1.4f, TextAlignmentOptions.Center, color).rectTransform;
            rt.sizeDelta = new Vector2(size, size);
            rt.localEulerAngles = new Vector3(0, 0, angle);
            return rt;
        }

        // ------------------------------------------------------------ key caps

        public const float KeyFontSize = 18; // about 13.5 px at 1456x819

        /// <summary>
        /// A key cap. Keyboard and mouse controls are text chips sized to a short name (the game's sprites have
        /// unreadably small lettering at this size); other devices use the game's icon when it has one.
        /// </summary>
        public static GameObject KeyIcon(Transform parent, InputControl control, string text, float height, out float width)
        {
            Sprite sprite = null;
            if (control != null && !(control.device is Keyboard) && !(control.device is Mouse))
            {
                try
                {
                    if (InputDeviceManager.instance != null)
                    {
                        string path = InputDeviceManager.GetPathWithoutDevice(control);
                        var (found, s) = InputDeviceManager.GetIcon(control.device, path, false);
                        Sprite def = null;
                        try { def = InputDeviceManager.GetDefaultIcon(); } catch { }
                        if (s && s != def) sprite = s; // the default icon means "unknown control": use a text chip
                    }
                    else LogOnce("iconsMissing", "[Editor] InputDeviceManager not loaded: key hints use text chips");
                }
                catch (Exception e) { LogOnce("iconErr", $"[Editor] game key icons unavailable, using text chips (logged once): {e.Message}"); }
            }
            if (sprite)
            {
                var img = Panel(parent, "Key " + control.name, Color.white);
                img.sprite = sprite;
                img.preserveAspect = true;
                img.raycastTarget = false;
                float aspect = sprite.rect.height > 0 ? sprite.rect.width / sprite.rect.height : 1f;
                width = height * Mathf.Clamp(aspect, 0.5f, 4f);
                Size(img.gameObject, width, height);
                return img.gameObject;
            }
            string label = text ?? KeyName(control);
            var chip = Panel(parent, "Key " + label, new Color(0.9f, 0.9f, 0.95f, 1f));
            chip.raycastTarget = false;
            var t = Text(chip.transform, label, KeyFontSize, TextAlignmentOptions.Center, new Color(0.08f, 0.08f, 0.12f, 1f));
            t.fontStyle = FontStyles.Bold;
            t.overflowMode = TextOverflowModes.Overflow; // never "Whe..."
            Stretch(t.rectTransform);
            width = Mathf.Max(height, LabelWidth(t, label, 12));
            Size(chip.gameObject, width, height);
            return chip.gameObject;
        }

        private static string KeyName(InputControl c)
        {
            if (c == null) return "?";
            switch (c.name)
            {
                case "ctrl": case "leftCtrl": case "rightCtrl": return "Ctrl";
                case "shift": case "leftShift": case "rightShift": return "Shift";
                case "alt": case "leftAlt": case "rightAlt": return "Alt";
                case "backspace": return "Bksp";
                case "delete": return "Del";
                case "enter": case "numpadEnter": return "Enter";
                case "escape": return "Esc";
                case "tab": return "Tab";
                case "space": return "Space";
                case "upArrow": return "Up";
                case "downArrow": return "Down";
                case "leftArrow": return "Left";
                case "rightArrow": return "Right";
                case "leftButton": return "LMB";
                case "rightButton": return "RMB";
                case "middleButton": return "MMB";
                case "scroll": return "Wheel";
                case "delta": case "position": return "Mouse";
                default: return string.IsNullOrEmpty(c.displayName) ? c.name : c.displayName;
            }
        }

        // ------------------------------------------------------------ game card style

        /// <summary>Card colours, taken from the game's obstacle card prefab when it is loaded (see <see cref="ResolveGameStyle"/>).</summary>
        public static Color CardBorder = new Color(1f, 0.76f, 0.18f, 1f);
        public static Color CardBackground = new Color(0.93f, 0.90f, 0.82f, 1f);
        public static Color CardText = new Color(0.12f, 0.10f, 0.16f, 1f);
        public static Color CardPreview = new Color(0.16f, 0.17f, 0.27f, 1f);
        private static bool _styleResolved;

        /// <summary>
        /// Reads the colours of the game's obstacle card prefab (<c>InGameMenu.obstacleSelectionElementPrefab</c>:
        /// border, background, name label) into <see cref="CardBorder"/>, <see cref="CardBackground"/>,
        /// <see cref="CardText"/> and <see cref="Accent"/>. Call before building panels. The prefab itself is not
        /// instantiated: scaled into a palette cell its nested canvases and rounded graphics overflow the panel
        /// (fix round 1), so the palette draws compact cards of its own in these colours. Retried until it succeeds.
        /// </summary>
        public static void ResolveGameStyle()
        {
            if (_styleResolved) return;
            try
            {
                var gm = GameManager.instance;
                var el = gm && gm.inGameMenu ? gm.inGameMenu.obstacleSelectionElementPrefab : null;
                if (!el) { LogOnce("cardMissing", "[Editor] the game's obstacle card prefab is not loaded: palette cards use the default colours", false); return; }
                bool Usable(Color c) => c.a > 0.5f && c != Color.white && c != Color.black;
                if (el.border && Usable(el.border.color)) CardBorder = Opaque(el.border.color);
                if (el.backgroundGraphic && el.backgroundGraphic.color.a > 0.5f) CardBackground = Opaque(el.backgroundGraphic.color);
                else if (el.backgroundImage && el.backgroundImage.color.a > 0.5f) CardBackground = Opaque(el.backgroundImage.color);
                if (el.nameLabel && el.nameLabel.color.a > 0.5f) CardText = Opaque(el.nameLabel.color);
                if (Mathf.Abs(Luma(CardText) - Luma(CardBackground)) < 0.35f) // unreadable pair: keep text dark or light
                    CardText = Luma(CardBackground) > 0.5f ? new Color(0.1f, 0.1f, 0.14f, 1f) : Color.white;
                if (Usable(CardBorder)) Accent = CardBorder;
                _styleResolved = true;
                LogOnce("card", $"[Editor] palette cards use the colours of the game's card '{el.name}' (border #{ColorUtility.ToHtmlStringRGB(CardBorder)}, " +
                                $"background #{ColorUtility.ToHtmlStringRGB(CardBackground)})", false);
            }
            catch (Exception e) { LogOnce("cardErr", $"[Editor] reading the game's card style failed, using default colours (logged once): {e.Message}"); }
        }

        private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);
        private static float Luma(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
    }

    /// <summary>Tells when a <see cref="UiKit.Slider"/> is pressed and let go, and holds its value label.</summary>
    public sealed class SliderPress : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public TMP_InputField Value;
        public string Shown; // the value's text as last set
        public Action Began, Ended;
        private bool _pressed;

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || _pressed) return;
            _pressed = true;
            UiKit.Safe("slider press", () => Began?.Invoke());
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) End();
        }

        // Esc during a drag in a test drive opens the pause menu, and the release is never reported. Late: a normal
        // release still changes the value in the EventSystem's Update, and that belongs to the drag.
        private void LateUpdate()
        {
            if (_pressed && Mouse.current?.leftButton.isPressed != true) End();
        }

        private void OnDisable() => End();

        private void End()
        {
            if (!_pressed) return;
            _pressed = false;
            UiKit.Safe("slider release", () => Ended?.Invoke());
        }
    }

    /// <summary>Dark, bold text on the current item of an opened dropdown list (its fill is the accent).</summary>
    public sealed class DropdownItemStyle : MonoBehaviour
    {
        private void Start()
        {
            var toggle = GetComponent<Toggle>();
            if (!toggle || !toggle.isOn) return;
            foreach (var t in GetComponentsInChildren<TMP_Text>(true))
            {
                t.color = new Color(0.1f, 0.08f, 0.02f, 1f);
                t.fontStyle = FontStyles.Bold;
            }
        }
    }

    /// <summary>Calls <see cref="Clicked"/> on a middle click on this object or a child that takes no clicks itself.</summary>
    internal sealed class MiddleClick : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
    {
        public Action Clicked;

        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData e)
        {
            if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Middle) Clicked?.Invoke();
        }
    }
}
