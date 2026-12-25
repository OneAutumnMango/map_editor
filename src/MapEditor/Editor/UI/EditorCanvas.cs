using System;
using System.Collections.Generic;
using MapEditor.Catalog;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// The editor's Screen Space Overlay canvas (sorted above the game HUD) and its panels: palette (left),
    /// inspector (right), map panel (top), hints row (bottom). Shown while the editor is in
    /// <see cref="EditorMode.Editing"/>, hidden otherwise; built on the first show and kept afterwards.
    /// <para>
    /// Uses the game's <see cref="EventSystem"/> when one is active with a working
    /// <see cref="InputSystemUIInputModule"/>; otherwise its own (Input System module, default actions).
    /// Text fields set <see cref="EditorInput.UiHasTextFocus"/> while focused. Buttons and closed dropdowns are
    /// deselected after use, so Enter (hold to place) and W/A/S/D never drive the UI.
    /// </para>
    /// </summary>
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
        private GameObject _selectedSince;
        private int _selectedFrames;
        private readonly List<RaycastResult> _hits = new List<RaycastResult>();
        private bool _loggedTickError;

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
                else Hide();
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
            EnsureEventSystem();
            _root.SetActive(true);
            _map.OnShow(_ctrl);
            _palette.OnShow(_ctrl);
            _inspector.OnShow(_ctrl);
            _hints.OnShow(_ctrl);
        }

        private void Hide()
        {
            if (_root) _root.SetActive(false);
            _palette?.OnHide();
            if (_ownEventSystem) _ownEventSystem.SetActive(false); // give the game's menus their EventSystem back
            try { _ctrl.Input.UiHasTextFocus = false; } catch { }
            var es = EventSystem.current;
            if (es && es.currentSelectedGameObject && _rootRect && es.currentSelectedGameObject.transform.IsChildOf(_rootRect))
                es.SetSelectedGameObject(null);
        }

        private void Build()
        {
            _root = new GameObject("MapEditorCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(_root);
            _root.SetActive(false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _rootRect = (RectTransform)_root.transform;

            var hidden = UiKit.Rect(_root.transform, "Templates");
            hidden.gameObject.SetActive(false);

            _map = new MapPanel(_rootRect);
            _palette = new PalettePanel(_rootRect, hidden);
            _inspector = new InspectorPanel(_rootRect);
            _hints = new HintsRow(_rootRect);
            _built = true;
            Plugin.Log.LogInfo($"[Editor] UI built (font '{(UiKit.Font ? UiKit.Font.name : "none")}', {PieceCatalog.Instance.Count} pieces in the palette)");
        }

        // ------------------------------------------------------------ EventSystem

        private void EnsureEventSystem()
        {
            var es = EventSystem.current;
            if (es && es.gameObject != _ownEventSystem && Usable(es))
            {
                if (_ownEventSystem && _ownEventSystem.activeSelf) _ownEventSystem.SetActive(false);
                if (!_loggedEs) { _loggedEs = true; Plugin.Log.LogInfo($"[Editor] UI uses the game's EventSystem '{es.name}'"); }
                return;
            }
            if (!_ownEventSystem)
            {
                _ownEventSystem = new GameObject("MapEditorEventSystem", typeof(EventSystem));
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

        private void Update()
        {
            if (!Visible || _ctrl == null || _ctrl.Mode != EditorMode.Editing) return;
            try
            {
                EnsureEventSystem();
                TextFocusAndSelection();
                var input = _ctrl.Input;
                if (input.ToggleHints) _hints.Toggle();
                if (input.TogglePalette) _palette.ToggleCollapsed();
                _map.Tick(_ctrl);
                _palette.Tick(_ctrl);
                _inspector.Tick(_ctrl);
            }
            catch (Exception e)
            {
                if (!_loggedTickError) { _loggedTickError = true; Plugin.Log.LogError($"[Editor] editor UI frame failed (logged once): {e}"); }
            }
        }

        // Step 6: a focused TMP field suppresses every editor and game action. Buttons and closed dropdowns are
        // deselected (Enter would click them again, W/A/S/D would navigate); an unfocused field is deselected after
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
                bool drop = (sel.GetComponent<Button>() && !sel.GetComponentInParent<TMP_Dropdown>()) ||
                            (dd && !dd.IsExpanded && _selectedFrames > 1) ||
                            (field && !field.isFocused && _selectedFrames > 3);
                if (drop) { es.SetSelectedGameObject(null); _selectedSince = null; }
            }
            else _selectedSince = null;
            _ctrl.Input.UiHasTextFocus = focus;
        }
    }
}
