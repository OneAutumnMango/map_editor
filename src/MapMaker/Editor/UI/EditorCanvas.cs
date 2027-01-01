using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Catalog;
using MapMaker.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// The editor's Screen Space Overlay canvas (sorted above the game HUD) and its panels: palette (left),
    /// inspector (right), map panel (top), hints row (bottom). Shown while the editor is in
    /// <see cref="EditorMode.Editing"/>, hidden otherwise (a test drive keeps the hints row and the surface preset
    /// panel); built on the first show and kept afterwards.
    /// <para>
    /// Uses the game's <see cref="EventSystem"/> when one is active with a working
    /// <see cref="InputSystemUIInputModule"/>; otherwise its own (Input System module, default actions).
    /// Text fields set <see cref="EditorInput.UiHasTextFocus"/> while focused. Buttons and closed dropdowns are
    /// deselected after use, so Enter (place) and W/A/S/D never drive the UI.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(-100)] // text focus is computed before EditorController.Update reads the input
    public sealed class EditorCanvas : MonoBehaviour
    {
        public const int SortingOrder = 1000;
        public static EditorCanvas Instance { get; private set; }

        /// <summary>True while the panels are on screen.</summary>
        public bool Visible => _root && _root.activeSelf;

        private EditorController _ctrl;
        private GameObject _root;
        private RectTransform _rootRect;
        private GameObject _ownEventSystem;
        private bool _built, _loggedEs;
        private MapPanel _map;
        private PalettePanel _palette;
        private InspectorPanel _inspector;
        private HintsRow _hints;
        private PresetPanel _presets;
        private readonly DriveHold _hold = new DriveHold();
        private GameObject _selectedSince;
        private int _selectedFrames;
        private readonly List<RaycastResult> _hits = new List<RaycastResult>();
        private bool _loggedTickError;
        private float _nextEsScan;
        private readonly HudHider _hud = new HudHider();
        private TMP_InputField _focused, _selectAllPending;
        private bool _hadTextFocus; // a field had focus last frame

        public MapPanel Map => _map;
        public PalettePanel Palette => _palette;
        public InspectorPanel Inspector => _inspector;
        public HintsRow Hints => _hints;

        /// <summary>Adds the canvas controller next to the editor controller.</summary>
        public static void Init(EditorController ctrl)
        {
            if (Instance || !ctrl) return;
            var c = ctrl.gameObject.AddComponent<EditorCanvas>();
            c._ctrl = ctrl;
            ctrl.ModeChanged += c.OnModeChanged;
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (_ctrl) _ctrl.ModeChanged -= OnModeChanged;
            _hud.Restore();
            _hold.Release();
            if (_root) Destroy(_root);
            if (_ownEventSystem) Destroy(_ownEventSystem);
            _palette?.Dispose();
            if (Instance == this) Instance = null;
        }

        private void OnModeChanged(EditorMode m)
        {
            try
            {
                if (m == EditorMode.Editing) Show();
                else
                {
                    Hide();
                    _presets?.Close(); // F6 brings it back during a drive
                    _hold.Release();
                    if (m == EditorMode.TestDrive) ShowDriveHints();
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] editor UI failed to {(m == EditorMode.Editing ? "open" : "close")}: {e}");
                try { if (_root) _root.SetActive(false); } catch { }
            }
        }

        // ------------------------------------------------------------ show / hide

        private void Show()
        {
            if (!_built) Build();
            _nextEsScan = 0;
            EnsureEventSystem();
            foreach (var panel in _offForDrive) if (panel) panel.SetActive(true);
            _offForDrive.Clear();
            _root.SetActive(true);
            _hud.Hide();
            _map.OnShow(_ctrl);
            _palette.OnShow(_ctrl);
            _inspector.OnShow(_ctrl);
            _hints.OnShow(_ctrl);
        }

        private void Hide()
        {
            if (_root) _root.SetActive(false);
            _hud.Restore();
            _palette?.OnHide();
            if (_ownEventSystem) _ownEventSystem.SetActive(false); // give the game's menus their EventSystem back
            _hadTextFocus = false;
            try { _ctrl.Input.UiHasTextFocus = false; } catch { }
            var es = EventSystem.current;
            if (es && es.currentSelectedGameObject && _rootRect && es.currentSelectedGameObject.transform.IsChildOf(_rootRect))
                es.SetSelectedGameObject(null);
        }

        private readonly List<GameObject> _offForDrive = new List<GameObject>();

        // The canvas comes back with only the hints row on it, and the preset panel if it is open; the game HUD stays
        // restored.
        private void ShowDriveHints()
        {
            if (!_built) return;
            foreach (Transform child in _rootRect)
                if (child.gameObject != _hints.Panel && child.gameObject != _presets.Panel && child.gameObject.activeSelf)
                {
                    child.gameObject.SetActive(false);
                    _offForDrive.Add(child.gameObject);
                }
            _root.SetActive(true);
            _hints.OnTestDrive();
        }

        private void Build()
        {
            _root = new GameObject("MapMakerCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(_root); // stays active while building: TMP measures text only on active objects
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _rootRect = (RectTransform)_root.transform;

            UiKit.ResolveGameStyle(); // the card colours and accent, before any panel reads them
            BuildCrosshair(); // first, so the panels draw over it
            _map = new MapPanel(_rootRect);
            _palette = new PalettePanel(_rootRect);
            _inspector = new InspectorPanel(_rootRect);
            _hints = new HintsRow(_rootRect);
            _presets = new PresetPanel(_rootRect);
            _built = true;
            Plugin.Log.LogInfo($"[Editor] UI built (font '{(UiKit.Font ? UiKit.Font.name : "none")}', {PieceCatalog.Instance.Count} pieces in the palette)");
        }

        // ------------------------------------------------------------ surface presets

        /// <summary>Opens or closes the surface preset panel, while editing or test driving.</summary>
        public void TogglePresets()
        {
            if (!_built || !_ctrl || _ctrl.Mode == EditorMode.Off) return;
            if (_presets.IsOpen)
            {
                _presets.Close();
                if (_ctrl.Mode == EditorMode.TestDrive) _hold.Release();
            }
            else if (GhostRecords.Validating) Toast.Show("Surfaces are locked while validating");
            else _presets.Open(_ctrl);
        }

        /// <summary>The test drive is ending: the cursor and input go back as the game had them. The panel stays open.</summary>
        internal void ReleaseDrive() => _hold.Release();

        private void PresetKey()
        {
            if (!_ctrl.Input.UiHasTextFocus && !Menus.SettingsMenu.IsOpen && MapMaker.Input.Keys.WasPressed(Plugin.PresetPanelKey.Value)) TogglePresets();
        }

        // ------------------------------------------------------------ box select

        private RectTransform _box;

        /// <summary>Draws the box-select rectangle between two screen points (pixels, any order).</summary>
        public void ShowSelectBox(Vector2 a, Vector2 b)
        {
            if (!_built) return;
            if (!_box) _box = BuildSelectBox();
            float scale = _root.GetComponent<Canvas>().scaleFactor;
            if (scale <= 0f) return;
            _box.anchoredPosition = Vector2.Min(a, b) / scale;
            _box.sizeDelta = (Vector2.Max(a, b) - Vector2.Min(a, b)) / scale;
            _box.gameObject.SetActive(true);
        }

        public void HideSelectBox()
        {
            if (_box) _box.gameObject.SetActive(false);
        }

        // A small white cross with a dark rim at the screen centre; no raycast targets.
        private void BuildCrosshair()
        {
            var root = UiKit.Rect(_rootRect, "Crosshair");
            var mid = new Vector2(0.5f, 0.5f);
            UiKit.Anchor(root, mid, mid, mid, Vector2.zero, Vector2.zero);
            void Bar(float w, float h, Color color)
            {
                var bar = UiKit.Panel(root, "Bar", color);
                bar.raycastTarget = false;
                UiKit.Anchor(bar.rectTransform, mid, mid, mid, Vector2.zero, new Vector2(w, h));
            }
            var rim = new Color(0f, 0f, 0f, 0.5f);
            Bar(16f, 4f, rim);
            Bar(4f, 16f, rim);
            Bar(14f, 2f, Color.white);
            Bar(2f, 14f, Color.white);
        }

        // A faint fill with a 2 px border; no raycast targets, so it never counts as "pointer over UI".
        private RectTransform BuildSelectBox()
        {
            var accent = UiKit.Accent;
            var fill = UiKit.Panel(_rootRect, "SelectBox", new Color(accent.r, accent.g, accent.b, 0.12f));
            fill.raycastTarget = false;
            var rt = fill.rectTransform;
            UiKit.Anchor(rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            void Edge(Vector2 min, Vector2 max, Vector2 size)
            {
                var edge = UiKit.Panel(rt, "Edge", accent);
                edge.raycastTarget = false;
                UiKit.Anchor(edge.rectTransform, min, max, (min + max) / 2f, Vector2.zero, size);
            }
            Edge(Vector2.zero, Vector2.right, new Vector2(0f, 2f));   // bottom
            Edge(Vector2.up, Vector2.one, new Vector2(0f, 2f));       // top
            Edge(Vector2.zero, Vector2.up, new Vector2(2f, 0f));      // left
            Edge(Vector2.right, Vector2.one, new Vector2(2f, 0f));    // right
            return rt;
        }

        // ------------------------------------------------------------ EventSystem

        private void EnsureEventSystem()
        {
            var es = EventSystem.current;
            // Prefer a usable game EventSystem even while ours is current: look for one about once a second.
            if ((!es || es.gameObject == _ownEventSystem || !Usable(es)) && Time.unscaledTime >= _nextEsScan)
            {
                _nextEsScan = Time.unscaledTime + 1f;
                foreach (var other in FindObjectsOfType<EventSystem>())
                    if (other && other.gameObject != _ownEventSystem && Usable(other)) { es = other; EventSystem.current = other; break; }
            }
            if (es && es.gameObject != _ownEventSystem && Usable(es))
            {
                if (_ownEventSystem && _ownEventSystem.activeSelf) _ownEventSystem.SetActive(false);
                if (!_loggedEs) { _loggedEs = true; Plugin.Log.LogInfo($"[Editor] UI uses the game's EventSystem '{es.name}'"); }
                return;
            }
            if (!_ownEventSystem)
            {
                _ownEventSystem = new GameObject("MapMakerEventSystem", typeof(EventSystem));
                DontDestroyOnLoad(_ownEventSystem);
                var module = _ownEventSystem.AddComponent<InputSystemUIInputModule>();
                module.AssignDefaultActions();
                Plugin.Log.LogInfo($"[Editor] UI created its own EventSystem (game's: {(es ? $"'{es.name}' not usable" : "none")})");
            }
            if (!_ownEventSystem.activeSelf) _ownEventSystem.SetActive(true);
            var own = _ownEventSystem.GetComponent<EventSystem>();
            if (EventSystem.current != own) EventSystem.current = own;
        }

        private static bool Usable(EventSystem es)
        {
            try
            {
                if (!es.isActiveAndEnabled) return false;
                var m = es.GetComponent<InputSystemUIInputModule>();
                return m && m.isActiveAndEnabled && m.point != null && m.point.action != null && m.point.action.enabled &&
                       m.leftClick != null && m.leftClick.action != null && m.leftClick.action.enabled;
            }
            catch { return false; }
        }

        /// <summary>True when the pointer is over one of the editor's panels (or an open dropdown list of ours).</summary>
        public bool IsPointerOverUi()
        {
            var es = EventSystem.current;
            if (!Visible || es == null || Mouse.current == null) return false;
            var data = new PointerEventData(es) { position = Mouse.current.position.ReadValue() };
            _hits.Clear();
            es.RaycastAll(data, _hits);
            foreach (var h in _hits)
                if (h.gameObject && h.gameObject.transform.IsChildOf(_rootRect)) return true;
            return false;
        }

        // ------------------------------------------------------------ frame

        // The strip's buttons need an EventSystem only while the game shows the cursor; the preset panel always does (the
        // game hides the cursor again and again, and an EventSystem that is switched off drops a slider drag).
        private void DriveTick()
        {
            try
            {
                PresetKey();
                if (_presets.IsOpen && GhostRecords.Validating) _presets.Close();
                if ((Cursor.visible || _presets.IsOpen) && !Menus.SettingsMenu.IsOpen) EnsureEventSystem();
                else if (_ownEventSystem && _ownEventSystem.activeSelf) _ownEventSystem.SetActive(false);
                TextFocusAndSelection();
                _presets.Tick(_ctrl);
                if (_presets.IsOpen) _hold.Tick(_ctrl.Player ? _ctrl.Player.inputs : null, _ctrl.Input.UiHasTextFocus);
                else _hold.Release();
                _hints.DriveTick();
            }
            catch (Exception e) { UiKit.LogOnce("driveTick", $"[Editor] test-drive strip frame failed (logged once): {e}"); }
        }

        private void Update()
        {
            if (_built && _ctrl != null && _ctrl.Mode == EditorMode.TestDrive) DriveTick();
            if (!Visible || _ctrl == null || _ctrl.Mode != EditorMode.Editing) return;
            try
            {
                EnsureEventSystem();
                _hud.Tick();
                TextFocusAndSelection();
                PresetKey();
                var input = _ctrl.Input;
                if (input.ToggleHints) _hints.Toggle();
                if (input.TogglePalette) _palette.ToggleCollapsed();
                _map.Tick(_ctrl);
                _hints.Tick();
                _palette.Tick(_ctrl);
                _inspector.Tick(_ctrl);
                _presets.Tick(_ctrl);
            }
            catch (Exception e)
            {
                if (!_loggedTickError) { _loggedTickError = true; Plugin.Log.LogError($"[Editor] editor UI frame failed (logged once): {e}"); }
            }
        }

        private void LateUpdate()
        {
            if (Visible) _hud.LateTick();
            _hold.LateTick();
        }

        // Step 6: a focused TMP field suppresses every editor and game action. Buttons, sliders and closed dropdowns are
        // deselected (Enter would click them again, W/A/S/D would navigate or move the slider); an unfocused field is deselected after
        // a few frames (Enter would re-open it), which leaves time for a click to focus it.
        private void TextFocusAndSelection()
        {
            var es = EventSystem.current;
            var sel = es ? es.currentSelectedGameObject : null;
            bool ours = sel && sel.transform.IsChildOf(_rootRect);
            bool focus = false;
            if (ours)
            {
                if (sel != _selectedSince) { _selectedSince = sel; _selectedFrames = 0; }
                else _selectedFrames++;
                var field = sel.GetComponent<TMP_InputField>();
                var dd = sel.GetComponent<TMP_Dropdown>();
                if (field) focus = field.isFocused;
                // Focusing a field selects all of its text, once the click that focused it is released (the click
                // itself places the caret); later clicks edit normally.
                if (field && focus && field != _focused) _selectAllPending = field;
                if (_selectAllPending == field && focus && (Mouse.current == null || !Mouse.current.leftButton.isPressed))
                {
                    // The stringPosition setter moves both anchor and focus, so it goes first (fix round 2).
                    int len = field.text.Length;
                    field.stringPosition = len;
                    field.selectionStringAnchorPosition = 0;
                    field.selectionStringFocusPosition = len;
                    field.ForceLabelUpdate();
                    _selectAllPending = null;
                }
                _focused = focus ? field : null;
                bool drop = sel.GetComponent<Slider>() || (sel.GetComponent<Button>() && !sel.GetComponentInParent<TMP_Dropdown>()) ||
                            (dd && !dd.IsExpanded && _selectedFrames > 1) ||
                            (field && !field.isFocused && _selectedFrames > 3);
                if (drop) { es.SetSelectedGameObject(null); _selectedSince = null; }
            }
            else _selectedSince = null;
            if (!focus) { _focused = null; _selectAllPending = null; }
            // One frame longer than the focus: TMP drops it on Esc or a world click before the editor reads that same
            // press, which would also drop, deselect or place.
            _ctrl.Input.UiHasTextFocus = focus || _hadTextFocus;
            _hadTextFocus = focus;
        }
    }

    /// <summary>
    /// The preset panel open during a test drive: the cursor is shown, and the mouse belongs to the panel (a click is
    /// also Jump or Boost, and moving it turns the camera). Keyboard and gamepad keep driving, except while a text field
    /// is being typed in.
    /// </summary>
    internal sealed class DriveHold
    {
        private bool _held, _typing, _prevVisible;
        private CursorLockMode _prevLock;
        private PlayerInput _inputs;
        private InputActionMap _map;
        private InputDevice[] _devices; // what the driving controls still listen to

        /// <summary>Every test-drive frame while the panel is open.</summary>
        public void Tick(PlayerInput inputs, bool typing)
        {
            if (!inputs) { Release(); return; }
            if (_held && inputs != _inputs) Release();
            if (!_held)
            {
                _held = true;
                _prevVisible = Cursor.visible;
                _prevLock = Cursor.lockState;
                _inputs = inputs;
                _map = inputs.actions.FindActionMap("Player");
            }
            // Again when the player's devices change: the game switches between keyboard and gamepad by itself.
            var all = inputs.devices;
            if (all.Count == 0) all = InputSystem.devices;
            if (_map != null && DevicesChanged(all))
            {
                _devices = all.Where(d => !(d is Mouse)).ToArray();
                Listen(new ReadOnlyArray<InputDevice>(_devices));
            }
            if (typing == _typing) return;
            _typing = typing;
            if (typing) inputs.DeactivateInput(); else inputs.ActivateInput();
        }

        // Runs every frame: allocates nothing.
        private bool DevicesChanged(ReadOnlyArray<InputDevice> all)
        {
            if (_devices == null) return true;
            int n = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is Mouse) continue;
                if (n >= _devices.Length || !ReferenceEquals(all[i], _devices[n])) return true;
                n++;
            }
            return n != _devices.Length;
        }

        /// <summary>The game hides the cursor many times a second: show it again.</summary>
        public void LateTick()
        {
            if (!_held) return;
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        }

        public void Release()
        {
            if (!_held) return;
            _held = false;
            if (!Menus.SettingsMenu.IsOpen) // it needs the cursor, and hides it when it closes
            {
                Cursor.visible = _prevVisible;
                Cursor.lockState = _prevLock;
            }
            try
            {
                if (_inputs)
                {
                    if (_typing) _inputs.ActivateInput();
                    if (_devices != null) Listen(null);
                }
            }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] giving the driving controls back failed: {e}"); }
            _inputs = null;
            _map = null;
            _devices = null;
            _typing = false;
        }

        // Null: the player's own devices again. Off and on, so that nothing held on a dropped device stays pressed.
        private void Listen(ReadOnlyArray<InputDevice>? devices)
        {
            bool on = _map.enabled;
            try
            {
                if (on) _map.Disable();
                _map.devices = devices;
            }
            finally { if (on) _map.Enable(); }
        }
    }

    /// <summary>
    /// Hides the game's race HUD while the editor is open (fix round 2). Only these canvases are touched:
    /// <c>InputDeviceHintsMenu</c> (always-shown, racing, placement, spectator, hand), the root canvases of
    /// <c>PlayerInGameStatsMenu</c> and <c>PlayerInGameObstacleMenu</c>, <c>InGameMenu.inGameCanvas</c> and the canvas
    /// holding <c>InGameMenu.timerMenu</c>. <c>InGameMenu.transitionCanvas</c> and the settings/pause canvases are
    /// always skipped, and other mods' canvases are never touched. <c>Canvas.enabled</c> is left to the game (it
    /// toggles it itself); instead an editor-owned <see cref="CanvasGroup"/> with alpha 0 is added to each and removed
    /// on <see cref="Restore"/>, and the canvas's own <see cref="GraphicRaycaster"/> is disabled meanwhile (the
    /// group's raycast/interactable setters are stripped in this build). If a canvas object refuses a second CanvasGroup, its
    /// existing group is overridden every LateUpdate and its values put back on restore.
    /// </summary>
    internal sealed class HudHider
    {
        private sealed class Hidden
        {
            public Canvas Canvas;
            public CanvasGroup Group;  // ours, removed on restore
            public CanvasGroup Shared; // the game's own group (fallback), restored to the saved values
            public float Alpha;
            public GraphicRaycaster Raycaster; // disabled by us, re-enabled on restore
        }

        private readonly List<Hidden> _hidden = new List<Hidden>();
        private float _next;
        private bool _active, _logged;

        public void Hide()
        {
            _active = true;
            _next = 0;
            Tick();
        }

        /// <summary>Looks for HUD canvases (new players' hint menus, ...) every 0.5 s.</summary>
        public void Tick()
        {
            if (!_active || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            try
            {
                int before = _hidden.Count;
                foreach (var c in Targets()) Add(c);
                // One line per show with the full list (Restore empties the list, so a re-entry is a fresh show, not
                // "more"); later rescans only report canvases that appeared since.
                if (!_logged && _hidden.Count > 0)
                {
                    _logged = true;
                    Plugin.Log.LogInfo($"[Editor] hid {_hidden.Count} game HUD canvas(es) while editing: {string.Join(", ", _hidden.ConvertAll(h => h.Canvas ? h.Canvas.name : "?"))}");
                }
                else if (_hidden.Count > before) Plugin.Log.LogInfo($"[Editor] hid {_hidden.Count - before} more game HUD canvas(es)");
            }
            catch (Exception e) { UiKit.LogOnce("hudHide", $"[Editor] hiding the game HUD failed (logged once): {e.Message}"); }
        }

        /// <summary>Re-applies the fallback overrides (the game may tween its own group's alpha).</summary>
        public void LateTick()
        {
            if (!_active) return;
            foreach (var h in _hidden)
                if (h.Shared) h.Shared.alpha = 0f;
        }

        private static IEnumerable<Canvas> Targets()
        {
            var skip = new HashSet<Canvas>();
            Menus.InGameMenu menu = null;
            try
            {
                var gm = Game.GameManager.instance;
                menu = gm ? gm.inGameMenu : null;
                if (menu && menu.transitionCanvas) skip.Add(menu.transitionCanvas);
                var sm = Menus.SettingsMenu.instance;
                if (sm) { if (sm.canvas) skip.Add(sm.canvas); if (sm.pauseMenuCanvas) skip.Add(sm.pauseMenuCanvas); }
            }
            catch (Exception e) { UiKit.LogOnce("hudSkip", $"[Editor] reading the game's menu canvases failed (logged once): {e.Message}"); }

            var list = new List<Canvas>();
            void Take(Canvas c) { if (c && c.renderMode != RenderMode.WorldSpace && !skip.Contains(c) && !list.Contains(c)) list.Add(c); }
            Try("hints", () =>
            {
                foreach (var m in UnityEngine.Object.FindObjectsOfType<global::UI.Inputs.InputDeviceHintsMenu>())
                {
                    Take(m.alwaysShownCanvas); Take(m.racingCanvas); Take(m.obstaclePlacementCanvas);
                    Take(m.spectatorCanvas); Take(m.obstacleHandCanvas);
                }
            });
            Try("stats", () => { foreach (var m in UnityEngine.Object.FindObjectsOfType<global::UI.PlayerInGameStatsMenu>()) Take(m.rootCanvas); });
            Try("obstacleMenu", () => { foreach (var m in UnityEngine.Object.FindObjectsOfType<global::UI.PlayerInGameObstacleMenu>()) Take(m.rootCanvas); });
            Try("inGame", () => { if (menu) Take(menu.inGameCanvas); });
            Try("timer", () => { if (menu && menu.timerMenu) Take(menu.timerMenu.GetComponentInParent<Canvas>()); });
            // Results panels (InGameMenu.ShowTimeTrialScores enables timeTrialScoreBoardCanvas, InGameMenu.cs:795-799):
            // a finished run's panel must not sit over the editor. Hidden by alpha only; the game still owns them.
            Try("scores", () =>
            {
                if (!menu) return;
                Take(menu.timeTrialScoreBoardCanvas);
                Take(menu.scoreBoardCanvas);
                Take(menu.endGameCanvas);
            });
            return list;
        }

        private static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { UiKit.LogOnce("hud" + what, $"[Editor] HUD canvas lookup '{what}' failed (logged once): {e.Message}"); }
        }

        private void Add(Canvas c)
        {
            foreach (var x in _hidden) if (x.Canvas == c) return;
            var go = c.gameObject;
            var existing = go.GetComponent<CanvasGroup>();
            CanvasGroup ours = null;
            try { ours = go.AddComponent<CanvasGroup>(); } catch { }
            Hidden h;
            if (ours)
            {
                ours.alpha = 0f;
                h = new Hidden { Canvas = c, Group = ours };
            }
            else if (existing)
            {
                h = new Hidden { Canvas = c, Shared = existing, Alpha = existing.alpha };
                existing.alpha = 0f;
                UiKit.LogOnce("hudShared", $"[Editor] canvas '{c.name}' already has a CanvasGroup: overriding its alpha while editing", false);
            }
            else return;
            // CanvasGroup.blocksRaycasts/interactable setters are stripped in this build: stop raycasts on the
            // canvas's own raycaster instead.
            var rc = go.GetComponent<GraphicRaycaster>();
            if (rc && rc.enabled) { rc.enabled = false; h.Raycaster = rc; }
            _hidden.Add(h);
        }

        public void Restore()
        {
            _active = false;
            foreach (var h in _hidden)
            {
                try
                {
                    // Immediately: a Hide in the same frame (test drive refused, back to editing) must not find and
                    // bind to a group that is about to die at the end of the frame.
                    if (h.Group) UnityEngine.Object.DestroyImmediate(h.Group);
                    // The game's own group: put our saved alpha back only if it still holds our override (the game
                    // may have tweened it meanwhile).
                    if (h.Shared && h.Shared.alpha == 0f) h.Shared.alpha = h.Alpha;
                    if (h.Raycaster) h.Raycaster.enabled = true;
                }
                catch (Exception e) { UiKit.LogOnce("hudRestore", $"[Editor] restoring a game canvas failed (logged once): {e.Message}"); }
            }
            _hidden.Clear();
            _logged = false;
        }
    }
}
