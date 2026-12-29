using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Levels;
using HarmonyLib;
using MapMaker.Discovery;
using MapMaker.Editor.UI;
using MapMaker.Format;
using MapMaker.Format.Editing;
using Menus;
using TMPro;
using UI;
using UI.VectorGraphics;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapMaker.Menu
{
    /// <summary>
    /// The main menu's entry to the editor: a <c>Map Maker</c> button copied from the game's Play button (placed right
    /// after it), and a Map Maker panel copied from the game-mode panel. The panel has New Map, which starts an empty
    /// map through <see cref="EditorLauncher.Launch(MapDocument, string, bool, Level)"/>, and Edit Map, which opens the
    /// <see cref="EditMapScreen"/>. Every step is guarded: a failure here leaves the stock menu working.
    /// </summary>
    internal static class MainMenuEntry
    {
        private static MainMenu _menu;
        private static CustomButton _button;
        private static GameObject _panel;
        private static CustomButton _template;
        private static CustomButton _back;
        private static CustomButton _origBack;
        private static TMP_Text _description;
        private static Vector2 _rowOffset;
        private static readonly List<GameObject> Rows = new List<GameObject>();
        private static bool _loggedHierarchy;

        /// <summary>True while our panel is shown.</summary>
        internal static bool PanelActive => _panel && _panel.activeInHierarchy;

        /// <summary>The main menu the entry was built on (null before, or destroyed with its scene).</summary>
        internal static MainMenu Menu => _menu;

        internal static void Build(MainMenu menu)
        {
            _menu = menu;
            _button = null; _panel = null; _template = null; _back = null; _origBack = null; _description = null;
            Rows.Clear();

            if (!_loggedHierarchy)
            {
                _loggedHierarchy = true;
                try
                {
                    if (menu.playButton) LogHierarchy(menu.playButton.transform.parent, "playButton parent");
                    if (menu.gameModesPanel) LogHierarchy(menu.gameModesPanel.transform, "gameModesPanel");
                }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] hierarchy log failed: {e}"); }
            }

            if (!menu.playButton || !menu.gameModesPanel || !menu.mainOptionPanel)
            {
                Plugin.Log.LogError("[Menu] MainMenu.playButton, gameModesPanel or mainOptionPanel is missing: no Map Maker button");
                return;
            }

            // The panel first: without a usable panel, no button.
            if (!BuildPanel(menu)) return;
            BuildButton(menu);
        }

        private static bool BuildPanel(MainMenu menu)
        {
            var src = menu.gameModesPanel;
            bool wasActive = src.activeSelf;
            src.SetActive(false); // the copy starts inactive, so nothing in it wakes up before it is stripped
            try { _panel = Object.Instantiate(src, src.transform.parent); }
            finally { src.SetActive(wasActive); }
            _panel.name = "MapMakerPanel";
            _panel.SetActive(false);

            var root = src.transform;
            _template = CopyOf<CustomButton>(root, menu.classicModeButton, "classicModeButton");
            _back = CopyOf<CustomButton>(root, menu.gameModeBackButton, "gameModeBackButton");
            if (!_template || !_back)
            {
                Plugin.Log.LogError("[Menu] the game-mode panel copy has no Classic or Back button: no Map Maker button");
                Object.Destroy(_panel);
                _panel = null;
                return false;
            }
            _origBack = menu.gameModeBackButton;
            _description = CopyOf<TMP_Text>(root, menu.gameModeDescriptionLabel, "gameModeDescriptionLabel");

            DestroyCopy(CopyOf<CustomButton>(root, menu.timeTrialModeButton, "timeTrialModeButton"));
            DestroyCopy(CopyOf<CustomButton>(root, menu.tutorialModeButton, "tutorialModeButton"));
            DestroyCopy(CopyOf<Transform>(root, menu.tutorialModeHighlight ? menu.tutorialModeHighlight.transform : null, "tutorialModeHighlight"));

            // The stock panel's spacers push Back below the screen once the rows fill the column; the player-count
            // badge belongs to game modes, not maps.
            foreach (Transform child in _panel.transform.Cast<Transform>().ToList())
                if (child.name.StartsWith("Spacer", StringComparison.Ordinal)) Object.DestroyImmediate(child.gameObject);
            var badge = _template.transform.Find("PlayerCount");
            if (badge) Object.DestroyImmediate(badge.gameObject);

            StripLocalization(_back);
            StripLocalization(_template);
            if (_description) DestroyLocalizeEvents(_description.gameObject);
            _back.onSubmit = new UnityEvent();
            _back.onSubmit.AddListener(OnBack);
            _template.gameObject.SetActive(false); // the row prototype

            var classic = menu.classicModeButton ? menu.classicModeButton.transform as RectTransform : null;
            var timeTrial = menu.timeTrialModeButton ? menu.timeTrialModeButton.transform as RectTransform : null;
            _rowOffset = classic && timeTrial ? timeTrial.anchoredPosition - classic.anchoredPosition : new Vector2(0, -100);
            Plugin.Log.LogInfo($"[Menu] Map Maker panel built (row offset {_rowOffset}, layout group: {(_template.transform.parent ? _template.transform.parent.GetComponent<LayoutGroup>()?.GetType().Name ?? "none" : "none")})");
            return true;
        }

        private static void BuildButton(MainMenu menu)
        {
            var play = menu.playButton;
            var go = play.gameObject;
            bool wasActive = go.activeSelf;
            go.SetActive(false);
            GameObject copy;
            try { copy = Object.Instantiate(go, go.transform.parent); }
            finally { go.SetActive(wasActive); }
            copy.name = "MapMakerButton";

            // Where it goes: right after Play when a LayoutGroup lays the column out; otherwise one step past the last
            // button of the column, so it never covers a stock button.
            Selectable anchor = play;
            var parent = play.transform.parent;
            if (!parent || !parent.GetComponent<LayoutGroup>())
            {
                var playRt = play.transform as RectTransform;
                var siblings = new List<Selectable>();
                if (parent)
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var c = parent.GetChild(i);
                        if (c == play.transform || c == copy.transform || !c.gameObject.activeSelf) continue;
                        var s = c.GetComponent<Selectable>();
                        if (s && c is RectTransform) siblings.Add(s);
                    }
                void Skip(string why)
                {
                    Plugin.Log.LogWarning($"[Menu] Play has no LayoutGroup and {why}: no Map Maker button");
                    Object.Destroy(copy);
                    if (_panel) Object.Destroy(_panel);
                    _panel = null;
                }
                if (!playRt || siblings.Count == 0) { Skip("no sibling buttons to line up with"); return; }
                Vector2 Pos(Selectable s) => ((RectTransform)s.transform).anchoredPosition;
                var origin = playRt.anchoredPosition;
                var nearest = siblings.OrderBy(s => (Pos(s) - origin).sqrMagnitude).First();
                var step = Pos(nearest) - origin;
                if (step.sqrMagnitude < 1f) { Skip($"'{nearest.name}' shares its position"); return; } // would cover a stock button
                var last = siblings.Concat(new[] { (Selectable)play }).OrderByDescending(s => Vector2.Dot(Pos(s) - origin, step)).First();
                anchor = last;
                var pos = Pos(last) + step;
                ((RectTransform)copy.transform).anchoredPosition = pos;
                Plugin.Log.LogInfo($"[Menu] no LayoutGroup on Play's parent: Map Maker button placed at {pos} (after '{last.name}', step {step} from '{nearest.name}')");
            }
            copy.transform.SetSiblingIndex(anchor.transform.GetSiblingIndex() + 1);

            _button = copy.GetComponent<CustomButton>();
            StripLocalization(_button);
            SetLabel(_button, "Map Maker");
            Tint(_button, OrangeHue);
            _button.onSubmit = new UnityEvent();
            _button.onSubmit.AddListener(() =>
            {
                try
                {
                    ShowPanel();
                    PlaySfx("PlayValidatePhase1Sfx");
                }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] Map Maker button failed: {e}"); }
            });

            var mode = play.navigation.mode;
            if (mode == Navigation.Mode.Explicit)
            {
                // Inserted after the anchor (Play, or the column's last button).
                var nav = anchor.navigation;
                var oldDown = nav.selectOnDown;
                nav.selectOnDown = _button;
                anchor.navigation = nav;

                var ours = _button.navigation;
                ours.mode = Navigation.Mode.Explicit;
                ours.selectOnUp = anchor;
                ours.selectOnDown = oldDown;
                _button.navigation = ours;

                if (oldDown)
                {
                    var n = oldDown.navigation;
                    n.selectOnUp = _button;
                    oldDown.navigation = n;
                }
            }
            copy.SetActive(true);
            Plugin.Log.LogInfo($"[Menu] Map Maker button added after '{anchor.name}' (navigation {mode})");
        }

        /// <summary>Turns every tinted colour of a copied button to one hue (same saturation and brightness, so the
        /// button keeps the column's look); whites and greys stay.</summary>
        private const float OrangeHue = 0.075f, SettingsBlueHue = 0.57f;

        private static void Tint(CustomButton button, float hue)
        {
            Color Shift(Color c)
            {
                Color.RGBToHSV(c, out _, out var s, out var v);
                if (s < 0.05f) return c;
                var o = Color.HSVToRGB(hue, s, v);
                o.a = c.a;
                return o;
            }
            button.defaultColor = Shift(button.defaultColor);
            button.hoverColor = Shift(button.hoverColor);
            button.pressColor = Shift(button.pressColor);
            button.defaultLabelColor = Shift(button.defaultLabelColor);
            button.hoverLabelColor = Shift(button.hoverLabelColor);
            foreach (var graphic in button.GetComponentsInChildren<Graphic>(true))
            {
                if (graphic is MaskableVectorGraphic vector)
                {
                    var old = vector.threeColorsGradient;
                    var keys = old.colorKeys;
                    for (int i = 0; i < keys.Length; i++) keys[i].color = Shift(keys[i].color);
                    vector.threeColorsGradient = new Gradient { colorKeys = keys, alphaKeys = old.alphaKeys };
                }
                else graphic.color = Shift(graphic.color);
            }
        }

        /// <summary>The panel's Back button: stripped, with the game's Back label once the panel has been shown.</summary>
        internal static CustomButton PanelBack => _back;

        /// <summary>Shows our panel, rebuilding its rows, and selects row <paramref name="select"/> (0 New Map, 1 Edit Map).</summary>
        internal static void ShowPanel(int select = 0)
        {
            try
            {
                if (!_panel || !_template || !_back || !_menu) return;
                if (_menu.eventSystem) _menu.eventSystem.SetSelectedGameObject(null);
                _menu.mainOptionPanel.SetActive(false);
                EnableSideButtons(false);
                _panel.SetActive(true);
                RefreshBackLabel();

                foreach (var r in Rows)
                    if (r) { r.SetActive(false); Object.Destroy(r); }
                Rows.Clear();
                if (_description) _description.text = "";

                bool anyMaps = MapRepository.Instance?.Maps.Any(m => m?.Doc != null && CustomLevels.StockHost(m.Doc.Host) != null) ?? false;
                var rows = new List<CustomButton>
                {
                    MakeRow(0, "New Map", "Start an empty map: choose its scenery in the editor", NewMap),
                    MakeRow(1, "Edit Map", anyMaps ? "Open one of your maps" : "No maps yet", EditMap),
                };

                // Explicit up/down chain through the rows and Back, wrapping.
                var chain = new List<Selectable>(rows) { _back };
                for (int i = 0; i < chain.Count; i++)
                {
                    var n = chain[i].navigation;
                    n.mode = Navigation.Mode.Explicit;
                    n.selectOnUp = chain[(i - 1 + chain.Count) % chain.Count];
                    n.selectOnDown = chain[(i + 1) % chain.Count];
                    chain[i].navigation = n;
                }

                Select(rows[Mathf.Clamp(select, 0, rows.Count - 1)]);
            }
            catch (Exception e) { Plugin.Log.LogError($"[Menu] showing the Map Maker panel failed: {e}"); }
        }

        private static CustomButton MakeRow(int index, string label, string description, Action onSubmit)
        {
            var parent = _template.transform.parent;
            var go = Object.Instantiate(_template.gameObject, parent); // the template is inactive: so is the copy
            go.name = "MapMakerRow" + index;
            if (parent && parent.GetComponent<LayoutGroup>())
                go.transform.SetSiblingIndex(_template.transform.GetSiblingIndex() + 1 + index);
            else if (go.transform is RectTransform rt && _template.transform is RectTransform trt)
                rt.anchoredPosition = trt.anchoredPosition + index * _rowOffset;

            var b = go.GetComponent<CustomButton>();
            b.useLocalizationString = false;
            b.labelContent = null;
            SetLabel(b, label);
            if (label == "Edit Map") Tint(b, SettingsBlueHue);
            b.onSubmit = new UnityEvent();
            b.onSubmit.AddListener(() =>
            {
                try { if (!EditorLauncher.Busy) onSubmit(); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] row '{label}' failed: {e}"); }
            });
            b.onEnter = new UnityEvent();
            b.onEnter.AddListener(() =>
            {
                try { if (_description) _description.text = description; }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] row description failed: {e}"); }
            });
            go.SetActive(true);
            Rows.Add(go);
            return b;
        }

        private static Level DefaultScenery() => CustomLevels.StockHost("Snake") ?? CustomLevels.Stock()?.FirstOrDefault();

        private static void NewMap()
        {
            string reason;
            try { reason = EditorLauncher.Launch(null, null, false, DefaultScenery()); }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Menu] launching the editor failed: {e}");
                reason = e.Message;
            }
            if (reason != null) Toast.Show($"Can't open the map maker: {reason}", 5);
        }

        private static void EditMap()
        {
            EditMapScreen.Open();
            if (!EditMapScreen.IsOpen) return; // it did not open: keep the panel
            if (_menu.eventSystem && _menu.eventSystem.currentSelectedGameObject &&
                _menu.eventSystem.currentSelectedGameObject.transform.IsChildOf(_panel.transform))
                _menu.eventSystem.SetSelectedGameObject(null);
            _panel.SetActive(false);
        }

        private static void OnBack()
        {
            try { GoBack(); }
            catch (Exception e) { Plugin.Log.LogError($"[Menu] Back failed: {e}"); }
        }

        /// <summary>
        /// Edit Map screen → panel; panel → main menu (our button selected). Returns false when neither is shown. While
        /// the editor is starting the input is swallowed (true, nothing changes).
        /// </summary>
        internal static bool GoBack()
        {
            bool screen = EditMapScreen.IsOpen;
            if (!screen && !PanelActive) return false;
            if (EditorLauncher.Busy) return true;
            if (screen && EditMapScreen.CancelRename()) { } // only the name being typed
            else if (screen)
                EditMapScreen.Close();
            else
            {
                foreach (var r in Rows)
                    if (r) { r.SetActive(false); Object.Destroy(r); }
                Rows.Clear();
                if (_menu.eventSystem) _menu.eventSystem.SetSelectedGameObject(null);
                _panel.SetActive(false);
                _menu.mainOptionPanel.SetActive(true);
                EnableSideButtons(true);
                if (_button) Select(_button);
            }
            PlaySfx("PlayCancelSfx");
            return true;
        }

        internal static void Select(CustomButton b)
        {
            b.useSounds = false;
            b.Select();
            b.useSounds = true;
        }

        internal static void PlaySfx(string method)
        {
            try { AccessTools.Method(typeof(MainMenu), method)?.Invoke(_menu, null); }
            catch (Exception e) { Plugin.Log.LogWarning($"[Menu] {method} failed: {e.Message}"); }
        }

        // The side buttons hide while our panel shows, as they do for the game's Collection panel.
        private static void EnableSideButtons(bool on)
        {
            try { AccessTools.Method(typeof(MainMenu), "EnableSideButtons")?.Invoke(_menu, new object[] { on }); }
            catch (Exception e) { Plugin.Log.LogWarning($"[Menu] EnableSideButtons({on}) failed: {(e.InnerException ?? e).Message}"); }
        }

        // Back keeps the game's own label: its localized string (the original's text is the serialized default until
        // the original has been shown once), else the original's current text.
        private static void RefreshBackLabel()
        {
            try
            {
                string text = null;
                if (_origBack && _origBack.labelContent != null && !_origBack.labelContent.IsEmpty)
                    text = _origBack.labelContent.GetLocalizedString();
                if (string.IsNullOrWhiteSpace(text) && _origBack)
                {
                    var ev = _origBack.GetComponentInChildren<LocalizeStringEvent>(true);
                    if (ev && ev.StringReference != null && !ev.StringReference.IsEmpty) text = ev.StringReference.GetLocalizedString();
                }
                if (string.IsNullOrWhiteSpace(text) && _origBack) text = LabelOf(_origBack)?.text;
                if (!string.IsNullOrWhiteSpace(text)) SetLabel(_back, text);
                else if (string.IsNullOrWhiteSpace(LabelOf(_back)?.text)) SetLabel(_back, "Back");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[Menu] Back label: {e.Message}"); }
        }

        internal static TMP_Text LabelOf(CustomButton b) =>
            b.label ? b.label : b.GetComponentInChildren<TMP_Text>(true);

        internal static void SetLabel(CustomButton b, string text)
        {
            var label = LabelOf(b);
            if (label) label.text = text;
        }

        internal static void StripLocalization(CustomButton b)
        {
            DestroyLocalizeEvents(b.gameObject);
            b.useLocalizationString = false;
            b.labelContent = null;
        }

        // Immediate: the copy is activated in this frame, and a LocalizeStringEvent left until the end of the frame
        // would write the game's string over ours.
        internal static void DestroyLocalizeEvents(GameObject go)
        {
            foreach (var e in go.GetComponentsInChildren<LocalizeStringEvent>(true))
                Object.DestroyImmediate(e);
        }

        private static void DestroyCopy(Component c)
        {
            if (c) Object.Destroy(c.gameObject);
        }

        /// <summary>The copy, under our panel, of <paramref name="original"/> (found by its path under <paramref name="root"/>).</summary>
        private static T CopyOf<T>(Transform root, Component original, string what) where T : Component
        {
            if (!original) { Plugin.Log.LogWarning($"[Menu] MainMenu.{what} is not set"); return null; }
            var path = PathUnder(root, original.transform);
            if (path == null) { Plugin.Log.LogWarning($"[Menu] MainMenu.{what} is not inside gameModesPanel"); return null; }
            var t = path.Length == 0 ? _panel.transform : _panel.transform.Find(path);
            var c = t ? t.GetComponent<T>() : null;
            if (!c) Plugin.Log.LogWarning($"[Menu] the copy of MainMenu.{what} ('{path}') was not found");
            return c;
        }

        private static string PathUnder(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (var cur = t; cur; cur = cur.parent)
            {
                if (cur == root) { parts.Reverse(); return string.Join("/", parts); }
                parts.Add(cur.name);
            }
            return null;
        }

        private static void LogHierarchy(Transform root, string what)
        {
            if (!root) { Plugin.Log.LogInfo($"[Menu] hierarchy of {what}: missing"); return; }
            var sb = new StringBuilder();
            sb.Append($"[Menu] hierarchy of {what}:");
            Walk(root, root.name, 0, sb);
            foreach (var line in sb.ToString().Split('\n'))
                Plugin.Log.LogInfo(line);
        }

        private static void Walk(Transform t, string path, int depth, StringBuilder sb)
        {
            var comps = t.GetComponents<Component>().Where(c => c).Select(c => c.GetType().Name);
            sb.Append($"\n[Menu]   {path} active={t.gameObject.activeSelf} [{string.Join(", ", comps)}]");
            if (t is RectTransform rt) sb.Append($" pos={rt.anchoredPosition} size={rt.sizeDelta}");
            var lg = t.GetComponent<LayoutGroup>();
            if (lg) sb.Append($" layout={lg.GetType().Name}");
            var sel = t.GetComponent<Selectable>();
            if (sel) sb.Append($" nav={sel.navigation.mode}");
            if (depth >= 4) return;
            for (int i = 0; i < t.childCount; i++)
            {
                var c = t.GetChild(i);
                Walk(c, path + "/" + c.name, depth + 1, sb);
            }
        }
    }

    [HarmonyPatch(typeof(MainMenu), "Awake")]
    internal static class MainMenuAwakePatch
    {
        private static void Postfix(MainMenu __instance)
        {
            if (MainMenu.instance != __instance) return; // a duplicate that destroys itself
            try { MainMenuEntry.Build(__instance); }
            catch (Exception e) { Plugin.Log.LogError($"[Menu] adding the Map Maker button failed: {e}"); }
        }
    }

    /// <summary>Escape / B while the Edit Map screen or our panel is shown: one step back. The game's handler is skipped then.</summary>
    [HarmonyPatch(typeof(MainMenu), "CancelInput")]
    internal static class MainMenuCancelPatch
    {
        private static bool Prefix()
        {
            try { return !MainMenuEntry.GoBack(); }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Menu] cancel failed: {e}");
                return true;
            }
        }
    }
}
