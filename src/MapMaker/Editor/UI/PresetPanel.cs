using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Building;
using MapMaker.Format;
using MapMaker.Format.Editing;
using Newtonsoft.Json;
using TMPro;
using Player;
using UnityEngine;
using UnityEngine.UI;
using World;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// The map's surface presets, and the player's library of them (<see cref="SurfaceStore"/>): pick, create, duplicate, delete, rename, and change base, tint and values. Edits go
    /// to a draft that only Save puts in the map, as one undoable command; the live scene hands it to the game at once,
    /// so the panel also works during a test drive. It follows the document, so undo shows here too.
    /// </summary>
    public sealed class PresetPanel
    {
        private const float Width = 400, LabelWidth = 60, ConfirmSeconds = 4;
        private static readonly string[] Tints = { "#B040FF", "#40C0FF", "#40E070", "#FFD040", "#FF5040", "#F0F0F0" };

        private sealed class Value
        {
            public string Label, Hint;
            public float Min, Max;
            public Func<SurfacePreset, float?> Get;
            public Action<SurfacePreset, float> Set;
            public Action<SurfacePreset> Reset; // back to the base surface's value, or the magnet setting's default
            public Func<Surface, float> OfBase;
            public Slider Slider;
            public bool MagmaOnly; // shown only for a surface that kills
        }

        // The ranges MapSerializer clamps to.
        private readonly Value[] _values =
        {
            new Value { Label = "Acceleration", Max = 5, Get = p => p.Acceleration, Set = (p, v) => p.Acceleration = v, Reset = p => p.Acceleration = null, OfBase = s => s.accelerationModifier },
            new Value { Label = "Friction", Max = 1, Get = p => p.Friction, Set = (p, v) => p.Friction = v, Reset = p => p.Friction = null, OfBase = s => s.friction },
            new Value { Label = "Grip", Max = 3, Get = p => p.Grip, Set = (p, v) => p.Grip = v, Reset = p => p.Grip = null, OfBase = s => s.stickyness },
            new Value { Label = "Drift friction", Max = 5, Get = p => p.DriftFriction, Set = (p, v) => p.DriftFriction = v, Reset = p => p.DriftFriction = null, OfBase = s => s.driftFriction },
            new Value { Label = "Slowdown", Max = 3, Hint = "Steadily slows a fast car while it is on the road, throttle or not. At 1 it loses 40% of top speed each second, higher is faster. It stops braking at about 40 km/h. 0 is off.", Get = p => p.Slowdown, Set = (p, v) => p.Slowdown = v, Reset = p => p.Slowdown = 0 },
            new Value { Label = "Magnet", Max = 3, Hint = "How hard the road pulls the car onto it, also on walls and ceilings. 1 is as strong as gravity. 0 is off.", Get = p => p.Magnet, Set = (p, v) => p.Magnet = v, Reset = p => p.Magnet = new SurfacePreset().Magnet },
            new Value { Label = "Magnet grab", Min = 0.5f, Max = 5, Hint = "How far from the road, in metres, the magnet still holds a car. Only used when Magnet is above 0.", Get = p => p.MagnetGrab, Set = (p, v) => p.MagnetGrab = v, Reset = p => p.MagnetGrab = new SurfacePreset().MagnetGrab },
            new Value { Label = "Magnet release", Max = 1, Hint = "Seconds the pull lasts after the car loses contact. Only used when Magnet is above 0.", Get = p => p.MagnetRelease, Set = (p, v) => p.MagnetRelease = v, Reset = p => p.MagnetRelease = new SurfacePreset().MagnetRelease },
            new Value { Label = "Magma time", Min = SurfacePreset.MinMagmaTime, Max = SurfacePreset.MaxMagmaTime, MagmaOnly = true, Get = p => p.MagmaTime, Set = (p, v) => p.MagmaTime = v, Reset = p => p.MagmaTime = null, OfBase = KillTime },
        };

        private static float KillTime(Surface s) =>
            s.carModifiers?.FirstOrDefault(m => m && m.killOnEnd) is CarModifier kill ? kill.durationSeconds : SurfacePreset.MinMagmaTime;

        private readonly GameObject _panel, _body;
        private readonly RectTransform _root, _rect;
        private readonly TMP_Dropdown _preset, _base;
        private readonly TMP_InputField _name;
        private readonly Button _duplicate, _delete, _magma, _locked, _reset, _save;
        private readonly GameObject[] _tintMarks = new GameObject[Tints.Length];

        private readonly List<string> _entries = new List<string>(); // null: nothing chosen
        private readonly List<string> _bases = new List<string>();
        private EditorController _ctrl;
        private SurfacePreset _draft;  // the panel's own copy of the shown preset
        private string _origin;        // the document's preset the draft was taken from, as JSON
        private string _selected;
        private int _index; // where _selected was: an undone rename or a delete leaves the choice in place
        // What is shown. Every preset change gives the document a new list.
        private MapDocument _shownDoc;
        private List<SurfacePreset> _shownList;
        private bool _stale = true;
        private int _shownLibrary;
        private readonly Button _keep, _forget;
        private float _keepUntil, _forgetUntil; // as _confirmUntil, for replacing in and removing from the library
        private float _confirmUntil; // a second click on Delete counts until then; 0: not asked

        /// <summary>The panel itself, which stays up during a test drive when it is open.</summary>
        public GameObject Panel => _panel;
        public bool IsOpen => _panel.activeSelf;

        public PresetPanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "PresetPanel", UiKit.PanelColor);
            _panel = bg.gameObject;
            _root = root;
            _rect = bg.rectTransform;
            UiKit.Anchor(_rect, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), Home, new Vector2(Width, 0));
            UiKit.Column(_panel, 6, 10);
            _panel.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var top = UiKit.Row(bg.transform, "Title", 28).transform;
            var title = UiKit.Text(top, "SURFACES", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            title.fontStyle = FontStyles.Bold;
            UiKit.Size(title.gameObject, -1, -1, 1);
            title.raycastTarget = true; // the panel is dragged by it
            var drag = title.gameObject.AddComponent<PanelDrag>();
            drag.Moved = delta => Place(_rect.anchoredPosition + delta);
            drag.Dropped = () =>
            {
                var moved = _rect.anchoredPosition - Home;
                Plugin.PresetPanelX.Value = moved.x;
                Plugin.PresetPanelY.Value = moved.y;
            };
            UiKit.Button(top, "Close", () => EditorCanvas.Instance.TogglePresets(), 70, 28, 15);

            _preset = UiKit.Dropdown(bg.transform, "Preset", OnPick, -1, 34);
            var buttons = UiKit.Row(bg.transform, "Buttons", 30).transform;
            UiKit.Button(buttons, "New", New, 90);
            _duplicate = UiKit.Button(buttons, "Duplicate", Duplicate, 120);
            _delete = UiKit.Button(buttons, "Delete", Delete, 150);
            ((Image)_delete.targetGraphic).color = UiKit.Danger;

            _body = UiKit.Rect(bg.transform, "Body").gameObject;
            UiKit.Column(_body, 6, 0);
            _name = UiKit.Input(Labelled("Name"), "Surface name", OnName);
            _name.characterLimit = SurfacePreset.MaxNameLength;
            _base = UiKit.Dropdown(Labelled("Base"), "Base", OnBase);
            var tints = Labelled("Tint");
            for (int i = 0; i < Tints.Length; i++)
            {
                string tint = Tints[i];
                var b = UiKit.Button(tints, "", () => Change(p => p.Tint = tint), 45);
                if (ColorUtility.TryParseHtmlString(tint, out var color)) ((Image)b.targetGraphic).color = color;
                var mark = UiKit.Panel(b.transform, "Current", new Color(0.05f, 0.05f, 0.1f, 1f));
                mark.raycastTarget = false;
                var middle = new Vector2(0.5f, 0.5f);
                UiKit.Anchor(mark.rectTransform, middle, middle, middle, Vector2.zero, new Vector2(12, 12));
                _tintMarks[i] = mark.gameObject;
            }
            foreach (var value in _values.Where(v => !v.MagmaOnly)) AddSlider(value);
            _magma = UiKit.Button(_body.transform, "Magma [  ]", () => Change(p => p.Magma = !p.Magma));
            foreach (var value in _values.Where(v => v.MagmaOnly)) AddSlider(value); // under the tick that shows it
            _locked = UiKit.Button(_body.transform, "Locked from traps [  ]", () => Change(p => p.Locked = !p.Locked));
            _reset = UiKit.Button(_body.transform, "Reset to default", ResetToDefault);
            _save = UiKit.Button(_body.transform, "Save", () => Save(), -1, 34);
            _keep = UiKit.Button(_body.transform, "Save to library", SaveToLibrary);
            _forget = UiKit.Button(_body.transform, "Remove from library", RemoveFromLibrary);
            _panel.SetActive(false);
        }

        private void AddSlider(Value value)
        {
            value.Slider = UiKit.Slider(_body.transform, value.Label, value.Min, value.Max,
                v => Change(p => value.Set(p, v)), () => { }, () => { }, () => Change(value.Reset));
            if (value.Hint == null) return;
            var hint = value.Slider.transform.parent.gameObject.AddComponent<HoverHint>();
            hint.Root = _root;
            hint.Message = value.Hint;
        }

        private Transform Labelled(string label)
        {
            var row = UiKit.Row(_body.transform, label, 30).transform;
            var t = UiKit.Text(row, label, 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(t.gameObject, LabelWidth, -1);
            return row;
        }

        // ------------------------------------------------------------ show

        /// <summary>Opens on the preset of the selected piece, else on the one shown last.</summary>
        public void Open(EditorController ctrl)
        {
            var s = ctrl.Session;
            if (s != null && s.Selection.Primary is int i && i >= 0 && i < s.Doc.Pieces.Count &&
                s.Doc.FindSurface(s.Doc.Pieces[i].Surface) is SurfacePreset used) _selected = used.Name;
            _stale = true;
            _panel.SetActive(true);
            Place(Home + new Vector2(Plugin.PresetPanelX.Value, Plugin.PresetPanelY.Value));
            Tick(ctrl);
        }

        public void Close()
        {
            if (_panel) _panel.SetActive(false); // the canvas may be going down with it
        }

        private static Vector2 Home => new Vector2(-(InspectorPanel.Width + 16), -(MapPanel.Height + 16));

        // Anchored top right. The title must stay on screen, also after a change of window size.
        private void Place(Vector2 at)
        {
            var screen = _root.rect.size;
            if (screen.x > Width && screen.y > 50)
                at = new Vector2(Mathf.Clamp(at.x, Width - screen.x, 0), Mathf.Clamp(at.y, 50 - screen.y, 0));
            _rect.anchoredPosition = at;
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            if (!IsOpen) return;
            if (_confirmUntil > 0 && Time.unscaledTime > _confirmUntil) AskDelete(0);
            if (_keepUntil > 0 && Time.unscaledTime > _keepUntil) AskKeep(0);
            if (_forgetUntil > 0 && Time.unscaledTime > _forgetUntil) AskForget(0);
            var doc = ctrl.Session?.Doc;
            if (_stale || _shownLibrary != SurfaceStore.Version || !ReferenceEquals(doc, _shownDoc) || !ReferenceEquals(doc?.Surfaces, _shownList)) Refresh(doc);
        }

        private void Refresh(MapDocument doc)
        {
            _stale = false;
            _shownDoc = doc;
            _shownList = doc?.Surfaces;
            AskDelete(0);
            AskKeep(0);
            AskForget(0);
            _shownLibrary = SurfaceStore.Version;

            int count = _shownList?.Count ?? 0;
            int at = count == 0 ? -1 : _shownList.FindIndex(x => Same(x.Name, _selected));
            if (at < 0) at = Math.Min(_index, count - 1);
            _index = Math.Max(at, 0);
            var p = at >= 0 ? _shownList[at] : null;
            _selected = p?.Name;

            var entries = new List<string>();
            if (p == null) entries.Add(null);
            if (count > 0) entries.AddRange(_shownList.Select(x => x.Name));
            // Then what the map lacks: the library's, and the built-ins.
            int inMap = entries.Count;
            if (doc != null)
            {
                entries.AddRange(SurfaceStore.All.Select(x => x.Name)
                    .Where(n => doc.FindSurface(n) == null && !SurfaceRegistry.IsGameSurfaceName(n)));
                entries.AddRange(SurfacePreset.BuiltIns().Select(x => x.Name)
                    .Where(n => doc.FindSurface(n) == null && SurfaceStore.Find(n) == null && !SurfaceRegistry.IsGameSurfaceName(n)));
            }
            Fill(_preset, _entries, entries, Math.Max(at, 0),
                 (name, i) => name == null ? "(choose a surface)" : i < inMap ? name
                     : name + (SurfaceStore.Find(name) != null ? " (library)" : " (built in)"));

            if (_duplicate.interactable != (p != null)) _duplicate.interactable = _delete.interactable = p != null;
            if (_body.activeSelf != (p != null)) _body.SetActive(p != null);
            string json = p == null ? null : JsonConvert.SerializeObject(p);
            if (json != _origin)
            {
                if (Dirty && json != JsonConvert.SerializeObject(_draft))
                    Toast.Show($"Unsaved changes to '{_draft.Name}' discarded", 3);
                _origin = json;
                _draft = p?.Clone();
            }
            if (p == null) return;
            if (_save.interactable != Dirty) { _save.interactable = Dirty; UiKit.SetOn(_save, Dirty); }
            bool builtIn = SurfacePreset.BuiltIn(p.Name) != null;
            p = _draft; // everything below shows the unsaved values

            UiKit.SetField(_name, p.Name);
            var game = SurfaceRegistry.GameSurfaces();
            var from = MapBuilder.FindSurface(p.Base, game);
            var bases = game.Where(x => x).Select(x => x.name).Distinct().ToList();
            if (!from) bases.Insert(0, p.Base); // not in this game: shown as the map has it
            Fill(_base, _bases, bases, from ? bases.IndexOf(from.name) : 0, (name, i) => name);
            for (int i = 0; i < Tints.Length; i++) _tintMarks[i].SetActive(Same(Tints[i], p.Tint));
            var killer = p.Magma ? MapBuilder.FindSurface("Magma", game) : from;
            bool kills = p.Magma || (from && from.carModifiers != null && from.carModifiers.Any(m => m && m.killOnEnd));
            foreach (var value in _values)
            {
                if (value.MagmaOnly) value.Slider.transform.parent.gameObject.SetActive(kills);
                var own = value.Get(p);
                var source = value.MagmaOnly ? killer : from;
                UiKit.SetSlider(value.Slider, own ?? (source ? value.OfBase(source) : value.Min), inherited: !own.HasValue);
            }
            var magma = _magma.GetComponentInChildren<TextMeshProUGUI>();
            string tick = p.Magma ? "Magma [x]" : "Magma [  ]";
            if (magma.text != tick) { magma.text = tick; UiKit.SetOn(_magma, p.Magma); }
            var locked = _locked.GetComponentInChildren<TextMeshProUGUI>();
            string lockTick = p.Locked ? "Locked from traps [x]" : "Locked from traps [  ]";
            if (locked.text != lockTick) { locked.text = lockTick; UiKit.SetOn(_locked, p.Locked); }
            if (_reset.gameObject.activeSelf != builtIn) _reset.gameObject.SetActive(builtIn);
            _forget.interactable = SurfaceStore.Find(p.Name) != null;
        }

        // New options only when they differ: a slider drag refreshes the panel many times a second.
        private static void Fill(TMP_Dropdown dd, List<string> shown, List<string> names, int value, Func<string, int, string> label)
        {
            if (!dd) return;
            var texts = names.Select(label).ToList();
            if (!names.SequenceEqual(shown) || !dd.options.Select(o => o.text).SequenceEqual(texts))
            {
                if (dd.IsExpanded) dd.Hide();
                shown.Clear();
                shown.AddRange(names);
                dd.ClearOptions();
                dd.AddOptions(texts);
            }
            dd.SetValueWithoutNotify(value);
            dd.RefreshShownValue();
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------ the list

        private void OnPick(int i)
        {
            _stale = true;
            var doc = _ctrl?.Session?.Doc;
            if (doc == null || i < 0 || i >= _entries.Count || _entries[i] == null) return;
            if (doc.FindSurface(_entries[i]) != null) _selected = _entries[i];
            else Add(SurfaceStore.Find(_entries[i])?.Clone() ?? SurfacePreset.BuiltIn(_entries[i]));
        }

        private void Add(SurfacePreset p)
        {
            var s = _ctrl.Session;
            var add = PresetEdits.Add(s.Doc, p);
            if (add == null)
            {
                Toast.Show($"Can't add a surface: a map can have at most {SurfacePreset.MaxPerMap}");
                return;
            }
            s.Execute(add);
            _selected = p.Name;
            _stale = true;
        }

        private void New()
        {
            var doc = _ctrl?.Session?.Doc;
            if (doc == null) return;
            var game = SurfaceRegistry.GameSurfaces();
            var from = MapBuilder.FindSurface(SurfacePreset.BuiltInMagnet().Base, game);
            if (!from) from = game.FirstOrDefault(x => x);
            if (!from) { Toast.Show("Can't add a surface: the game's surfaces are not loaded"); return; }
            Add(new SurfacePreset { Name = PresetEdits.FreeName(doc, "Custom"), Base = from.name, Tint = Tints[1] });
        }

        private void Duplicate()
        {
            if (!(Current() is SurfacePreset p)) return;
            var copy = (_draft ?? p).Clone(); // unsaved changes go to the copy
            copy.Name = PresetEdits.FreeName(_ctrl.Session.Doc, p.Name);
            _draft = null;
            Add(copy);
        }

        private void Delete()
        {
            if (!(Current() is SurfacePreset p)) return;
            var s = _ctrl.Session;
            int used = s.Doc.Pieces.Count(x => Same(x.Surface, p.Name) || Same(x.EdgeSurface, p.Name));
            if (used > 0 && _confirmUntil <= 0)
            {
                AskDelete(Time.unscaledTime + ConfirmSeconds);
                Toast.Show($"{used} piece(s) use '{p.Name}' and would go back to {p.Base}: click again to delete it", ConfirmSeconds);
                return;
            }
            AskDelete(0);
            s.Execute(PresetEdits.Delete(s.Doc, p.Name));
        }

        private void AskDelete(float until)
        {
            _confirmUntil = until;
            var label = _delete.GetComponentInChildren<TextMeshProUGUI>();
            string text = until > 0 ? "Click again" : "Delete";
            if (label.text != text) label.text = text;
        }

        // ------------------------------------------------------------ the chosen preset

        private SurfacePreset Current() => _ctrl?.Session?.Doc.FindSurface(_selected);

        private bool Dirty => _draft != null && JsonConvert.SerializeObject(_draft) != _origin;

        private void Change(Action<SurfacePreset> edit)
        {
            if (_draft == null) return;
            edit(_draft);
            _stale = true;
        }

        private void OnName(string text)
        {
            Change(p => p.Name = text.Trim());
        }

        private void OnBase(int i)
        {
            if (i >= 0 && i < _bases.Count) Change(p => p.Base = _bases[i]);
        }

        private void ResetToDefault()
        {
            var builtIn = _draft == null ? null : SurfacePreset.BuiltIn(_draft.Name);
            if (builtIn == null) return;
            builtIn.Name = _draft.Name;
            _draft = builtIn;
            _stale = true;
        }

        // Saves to the map first, so the library never holds what the map refused.
        private void SaveToLibrary()
        {
            if (!(Current() is SurfacePreset) || _draft == null || (Dirty && !Save())) return;
            var p = Current();
            if (p == null) return;
            var kept = SurfaceStore.Find(p.Name);
            if (kept != null && JsonConvert.SerializeObject(kept) != JsonConvert.SerializeObject(p) && _keepUntil <= 0)
            {
                AskKeep(Time.unscaledTime + ConfirmSeconds);
                Toast.Show($"The library has a different '{p.Name}': click again to replace it", ConfirmSeconds);
                return;
            }
            AskKeep(0);
            if (SurfaceStore.Put(p)) Toast.Show($"'{p.Name}' is in your library, for all maps", 2);
        }

        private void RemoveFromLibrary()
        {
            if (!(Current() is SurfacePreset p) || SurfaceStore.Find(p.Name) == null) return;
            if (_forgetUntil <= 0)
            {
                AskForget(Time.unscaledTime + ConfirmSeconds);
                Toast.Show($"Click again to remove '{p.Name}' from the library. Maps that use it keep it.", ConfirmSeconds);
                return;
            }
            AskForget(0);
            if (SurfaceStore.Remove(p.Name)) Toast.Show($"Removed '{p.Name}' from the library", 2);
        }

        private void AskKeep(float until)
        {
            _keepUntil = until;
            Label(_keep, until > 0 ? "Click again to replace" : "Save to library");
        }

        private void AskForget(float until)
        {
            _forgetUntil = until;
            Label(_forget, until > 0 ? "Click again to remove" : "Remove from library");
        }

        private static void Label(Button b, string text)
        {
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            if (label.text != text) label.text = text;
        }

        private bool Save()
        {
            if (!(Current() is SurfacePreset p) || !Dirty) return false;
            var s = _ctrl.Session;
            string name = _draft.Name;
            var other = s.Doc.FindSurface(name);
            string refused = name.Length == 0 ? "A surface needs a name"
                : name != p.Name && SurfaceRegistry.IsGameSurfaceName(name) ? $"The game already has a surface called '{name}'"
                : other != null && other != p ? $"This map already has a surface called '{name}'"
                : null;
            var save = refused == null ? PresetEdits.Save(s.Doc, p.Name, _draft) : null;
            if (save == null)
            {
                Toast.Show(refused ?? "A surface name can't have < or > or invisible characters", 4);
                return false;
            }
            s.Execute(save);
            _selected = name;
            _stale = true;
            Toast.Show($"Saved '{name}'", 2);
            return true;
        }
    }
}
