using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Menus.UI;
using Obstacles;
using Obstacles.ObstacleAffixes;
using TMPro;
using UI.Inputs;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// Factory helpers for the editor UI (uGUI + TMP built from code, spike §3 and §8 option (b)). Game assets are
    /// reused where they exist: the obstacle selection font (<c>InGameMenu.obstacleSelectionLabel.font</c>), the
    /// obstacle card prefab (<c>InGameMenu.obstacleSelectionElementPrefab</c>) and its accent colour, and the key icons
    /// (<c>InputDeviceManager.GetIcon</c>). Each reuse is wrapped in try/catch with a plain fallback and logged once.
    /// </summary>
    public static class UiKit
    {
        // ---- theme (dark translucent panels with the card's warm accent, like the game's placement screens) ----
        public static Color PanelColor = new Color(0.06f, 0.07f, 0.13f, 0.88f);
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

        public static TextMeshProUGUI Text(Transform parent, string text, float size = 18, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, Color? color = null)
        {
            var rt = Rect(parent, "Text");
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var f = Font;
            if (f) t.font = f;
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
            return f;
        }

        /// <summary>Sets the text without firing events, unless the field is being edited.</summary>
        public static void SetField(TMP_InputField f, string text)
        {
            if (!f || f.isFocused) return;
            if (f.text != text) f.SetTextWithoutNotify(text ?? "");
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
                t.color = TextColor;
                t.fontSize = 16;
            }
            foreach (var img in go.GetComponentsInChildren<Image>(true))
            {
                if (img.gameObject == go) img.color = FieldColor;
                else if (img.name == "Template") img.color = SubPanelColor;
                else if (img.name == "Item Background") img.color = new Color(0.25f, 0.27f, 0.42f, 1f);
                else if (img.name == "Item Checkmark" || img.name == "Arrow") img.color = Accent;
            }
            var tmpl = dd.template;
            if (tmpl) tmpl.sizeDelta = new Vector2(tmpl.sizeDelta.x, 260);
            if (onChanged != null) dd.onValueChanged.AddListener(i => Safe("dropdown " + name, () => onChanged(i)));
            return dd;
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

        // ------------------------------------------------------------ key icons

        /// <summary>
        /// The game's icon for a control (<c>InputDeviceManager.GetIcon</c> with the path the game's own hint UI uses),
        /// or a text chip with the control's display name.
        /// </summary>
        public static GameObject KeyIcon(Transform parent, InputControl control, float height = 30) =>
            KeyIcon(parent, control, null, height);

        /// <summary><see cref="KeyIcon(Transform, InputControl, float)"/>; <paramref name="text"/> is used when there is no control or icon.</summary>
        public static GameObject KeyIcon(Transform parent, InputControl control, string text, float height = 30)
        {
            Sprite sprite = null;
            if (control != null)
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
                Size(img.gameObject, height * Mathf.Clamp(aspect, 0.5f, 4f), height);
                return img.gameObject;
            }
            string label = text ?? (control != null ? (string.IsNullOrEmpty(control.displayName) ? control.name : control.displayName) : "?");
            var chip = Panel(parent, "Key " + label, new Color(0.9f, 0.9f, 0.95f, 1f));
            chip.raycastTarget = false;
            var t = Text(chip.transform, label, height * 0.55f, TextAlignmentOptions.Center, new Color(0.08f, 0.08f, 0.12f, 1f));
            t.fontStyle = FontStyles.Bold;
            Stretch(t.rectTransform, 4, 4, 0, 0);
            Size(chip.gameObject, Mathf.Max(height, 10 + label.Length * height * 0.36f), height);
            return chip.gameObject;
        }

        // ------------------------------------------------------------ game card

        private static GameObject _cardTemplate;
        private static Vector2 _cardSize;

        /// <summary>
        /// A styled, script-free copy of the game's obstacle card (<c>obstacleSelectionElementPrefab</c>), kept inactive
        /// under <paramref name="hidden"/>; null when the prefab is not loaded (plain cards are used then).
        /// Retried on later calls until it succeeds once.
        /// </summary>
        public static GameObject CardTemplate(Transform hidden, out Vector2 size)
        {
            size = _cardSize;
            if (_cardTemplate) return _cardTemplate;
            try
            {
                var gm = GameManager.instance;
                var prefab = gm && gm.inGameMenu ? gm.inGameMenu.obstacleSelectionElementPrefab : null;
                if (!prefab) { LogOnce("cardMissing", "[Editor] the game's obstacle card prefab is not loaded: palette uses plain cards"); return null; }
                var go = UObject.Instantiate(prefab.gameObject, hidden, false);
                go.name = "MapEditorCardTemplate";
                var el = go.GetComponentInChildren<ObstacleSelectionElement>(true);
                if (el)
                {
                    InitCard(el);
                    el.enabled = false; // its LateUpdate reads the selection canvas; the card is only a look here
                }
                foreach (var er in go.GetComponentsInChildren<Effects.MotionEasing.EasedRotation>(true)) er.enabled = false;
                foreach (var g in go.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
                foreach (var s in go.GetComponentsInChildren<Selectable>(true)) s.enabled = false;
                var rt = (RectTransform)go.transform;
                var r = rt.rect.size;
                _cardSize = r.x > 1 && r.y > 1 ? r : new Vector2(240, 340);
                go.SetActive(false);
                _cardTemplate = go;
                size = _cardSize;
                LogOnce("card", $"[Editor] palette cards use the game's obstacle card '{prefab.name}' ({_cardSize.x:0}x{_cardSize.y:0})", false);
                return go;
            }
            catch (Exception e)
            {
                LogOnce("cardErr", $"[Editor] the game's obstacle card failed, palette uses plain cards (logged once): {e}");
                return null;
            }
        }

        // ObstacleSelectionElement.Init with any loaded description (for its style), then the resets of
        // ObstacleCollectionGridUi.Init (cards start hidden for their deal-in animation).
        private static void InitCard(ObstacleSelectionElement el)
        {
            try
            {
                ObstacleDescription desc = null;
                var om = ObstacleManager.instance;
                if (om && om.allowedObstacleDescriptions != null) desc = om.allowedObstacleDescriptions.FirstOrDefault(d => d);
                if (!desc) desc = Resources.FindObjectsOfTypeAll<ObstacleDescription>().FirstOrDefault(d => d && !d.isFullArt);
                if (desc && ObstacleAffixManager.instance) el.Init(desc, ObstacleAffixManager.None);
                else LogOnce("cardInit", "[Editor] no obstacle description/affix manager loaded: the card keeps its prefab style", false);
            }
            catch (Exception e) { LogOnce("cardInitErr", $"[Editor] obstacle card Init failed, using its prefab style (logged once): {e.Message}"); }
            void One(Transform t) { if (t) t.localScale = Vector3.one; }
            try
            {
                One(el.visualMainContainer); One(el.mainShadow); One(el.cardWidth); One(el.nameContainer);
                if (el.typeIcon) One(el.typeIcon.rectTransform.parent);
                if (el.moveTypeIcon) One(el.moveTypeIcon.rectTransform.parent);
                if (el.rotateTypeIcon) One(el.rotateTypeIcon.rectTransform.parent);
                if (el.bodyTypeIcon) One(el.bodyTypeIcon.rectTransform.parent);
                if (el.cardBack) el.cardBack.gameObject.SetActive(false);
                if (el.cardOverlay) el.cardOverlay.gameObject.SetActive(false);
                if (el.iconsContainer) el.iconsContainer.gameObject.SetActive(false); // obstacle type icons mean nothing for a piece
                if (el.rarityIconHolder) el.rarityIconHolder.gameObject.SetActive(false);
                if (el.affixNameContainer) el.affixNameContainer.gameObject.SetActive(false);
                if (el.nameLabel) { var c = el.nameLabel.color; c.a = 1; el.nameLabel.color = c; }
                if (el.border && el.border.color.a > 0.5f && el.border.color != Color.white)
                    Accent = new Color(el.border.color.r, el.border.color.g, el.border.color.b, 1f);
            }
            catch (Exception e) { LogOnce("cardReset", $"[Editor] obstacle card reset failed (logged once): {e.Message}"); }
        }

        /// <summary>The parts of a game card clone that the palette fills.</summary>
        public sealed class CardParts
        {
            public TMP_Text Name, Description;
            public RawImage Preview;
        }

        /// <summary>A clone of the card template with its name/description/preview found; null on failure.</summary>
        public static GameObject CloneCard(GameObject template, Transform parent, out CardParts parts)
        {
            parts = null;
            try
            {
                var go = UObject.Instantiate(template, parent, false);
                go.name = "GameCard";
                var el = go.GetComponentInChildren<ObstacleSelectionElement>(true);
                if (!el) { UObject.Destroy(go); return null; }
                parts = new CardParts { Name = el.nameLabel, Description = el.descriptionLabel, Preview = el.previewImage };
                go.SetActive(true);
                return go;
            }
            catch (Exception e)
            {
                LogOnce("cloneCard", $"[Editor] cloning the game card failed, using plain cards (logged once): {e.Message}");
                return null;
            }
        }
    }
}
