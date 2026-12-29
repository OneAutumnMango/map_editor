using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Building;
using MapMaker.Format;
using MapMaker.Format.Editing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using World;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// The map's surface presets: pick, create, duplicate, delete, rename, and change base, tint and values. Every
    /// change is an undoable command; the live scene hands the result to the game at once, so the panel also works
    /// during a test drive. It follows the document, so undo shows here too.
    /// </summary>
    public sealed class PresetPanel
    {
        private const float Width = 400, LabelWidth = 60, ConfirmSeconds = 4;
        private static readonly string[] Tints = { "#B040FF", "#40C0FF", "#40E070", "#FFD040", "#FF5040", "#F0F0F0" };
        private static readonly string MagnetName = SurfacePreset.BuiltInMagnet().Name;

        private sealed class Value
        {
            public string Label;
            public float Min, Max;
            public Func<SurfacePreset, float?> Get;
            public Action<SurfacePreset, float> Set;
            public Func<Surface, float> OfBase;
            public Slider Slider;
        }

        // The ranges MapSerializer clamps to.
        private readonly Value[] _values =
        {
            new Value { Label = "Acceleration", Max = 5, Get = p => p.Acceleration, Set = (p, v) => p.Acceleration = v, OfBase = s => s.accelerationModifier },
            new Value { Label = "Friction", Max = 1, Get = p => p.Friction, Set = (p, v) => p.Friction = v, OfBase = s => s.friction },
            new Value { Label = "Grip", Max = 3, Get = p => p.Grip, Set = (p, v) => p.Grip = v, OfBase = s => s.stickyness },
            new Value { Label = "Drift friction", Max = 5, Get = p => p.DriftFriction, Set = (p, v) => p.DriftFriction = v, OfBase = s => s.driftFriction },
            new Value { Label = "Bounce", Max = 1, Get = p => p.Bounce, Set = (p, v) => p.Bounce = v, OfBase = s => s.bouncyness },
            new Value { Label = "Magnet", Max = 3, Get = p => p.Magnet, Set = (p, v) => p.Magnet = v },
            new Value { Label = "Magnet grab", Min = 0.5f, Max = 5, Get = p => p.MagnetGrab, Set = (p, v) => p.MagnetGrab = v },
            new Value { Label = "Magnet release", Max = 1, Get = p => p.MagnetRelease, Set = (p, v) => p.MagnetRelease = v },
        };

        private readonly GameObject _panel, _body;
        private readonly TMP_Dropdown _preset, _base;
        private readonly TMP_InputField _name;
        private readonly Button _duplicate, _delete, _magma, _reset;
        private readonly GameObject[] _tintMarks = new GameObject[Tints.Length];

        private readonly List<string> _entries = new List<string>(); // null: nothing chosen
        private readonly List<string> _bases = new List<string>();
        private EditorController _ctrl;
        private EditSession _gesture;
        private string _selected;
        private int _index; // where _selected was: an undone rename or a delete leaves the choice in place
        // What is shown. Every preset change gives the document a new list.
        private MapDocument _shownDoc;
        private List<SurfacePreset> _shownList;
        private bool _stale = true;
        private float _confirmUntil; // a second click on Delete counts until then; 0: not asked

        /// <summary>The panel itself, which stays up during a test drive when it is open.</summary>
        public GameObject Panel => _panel;
        public bool IsOpen => _panel.activeSelf;

        public PresetPanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "PresetPanel", UiKit.PanelColor);
            _panel = bg.gameObject;
            UiKit.Anchor(bg.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1),
                         new Vector2(-(InspectorPanel.Width + 16), -(MapPanel.Height + 16)), new Vector2(Width, 0));
            UiKit.Column(_panel, 6, 10);
            _panel.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var top = UiKit.Row(bg.transform, "Title", 28).transform;
            var title = UiKit.Text(top, "SURFACES", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            title.fontStyle = FontStyles.Bold;
            UiKit.Size(title.gameObject, -1, -1, 1);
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
            foreach (var value in _values)
                value.Slider = UiKit.Slider(_body.transform, value.Label, value.Min, value.Max,
                    v => Change(p => value.Set(p, v)), BeginGesture, EndGesture);
            _magma = UiKit.Button(_body.transform, "Magma [  ]", () => Change(p => p.Magma = !p.Magma));
            _reset = UiKit.Button(_body.transform, "Reset to default", ResetToDefault);
            _panel.SetActive(false);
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
            Tick(ctrl);
        }

        public void Close() => _panel.SetActive(false);

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            if (!IsOpen) return;
            if (_confirmUntil > 0 && Time.unscaledTime > _confirmUntil) AskDelete(0);
            var doc = ctrl.Session?.Doc;
            if (_stale || !ReferenceEquals(doc, _shownDoc) || !ReferenceEquals(doc?.Surfaces, _shownList)) Refresh(doc);
        }

        private void Refresh(MapDocument doc)
        {
            _stale = false;
            _shownDoc = doc;
            _shownList = doc?.Surfaces;
            AskDelete(0);

            int count = _shownList?.Count ?? 0;
            int at = count == 0 ? -1 : _shownList.FindIndex(x => Same(x.Name, _selected));
            if (at < 0) at = Math.Min(_index, count - 1);
            _index = Math.Max(at, 0);
            var p = at >= 0 ? _shownList[at] : null;
            _selected = p?.Name;

            var entries = new List<string>();
            if (p == null) entries.Add(null);
            if (count > 0) entries.AddRange(_shownList.Select(x => x.Name));
            bool offerMagnet = doc != null && doc.FindSurface(MagnetName) == null && !SurfaceRegistry.IsGameSurfaceName(MagnetName);
            if (offerMagnet) entries.Add(MagnetName);
            Fill(_preset, _entries, entries, Math.Max(at, 0),
                 (name, i) => name == null ? "(choose a surface)" : offerMagnet && i == entries.Count - 1 ? name + " (built in)" : name);

            if (_duplicate.interactable != (p != null)) _duplicate.interactable = _delete.interactable = p != null;
            if (_body.activeSelf != (p != null)) _body.SetActive(p != null);
            if (p == null) return;

            UiKit.SetField(_name, p.Name);
            var game = SurfaceRegistry.GameSurfaces();
            var from = MapBuilder.FindSurface(p.Base, game);
            var bases = game.Where(x => x).Select(x => x.name).Distinct().ToList();
            if (!from) bases.Insert(0, p.Base); // not in this game: shown as the map has it
            Fill(_base, _bases, bases, from ? bases.IndexOf(from.name) : 0, (name, i) => name);
            for (int i = 0; i < Tints.Length; i++) _tintMarks[i].SetActive(Same(Tints[i], p.Tint));
            foreach (var value in _values)
            {
                var own = value.Get(p);
                UiKit.SetSlider(value.Slider, own ?? (from ? value.OfBase(from) : value.Min), inherited: !own.HasValue);
            }
            var magma = _magma.GetComponentInChildren<TextMeshProUGUI>();
            string tick = p.Magma ? "Magma [x]" : "Magma [  ]";
            if (magma.text != tick) { magma.text = tick; UiKit.SetOn(_magma, p.Magma); }
            bool magnet = Same(p.Name, MagnetName);
            if (_reset.gameObject.activeSelf != magnet) _reset.gameObject.SetActive(magnet);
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
            else Add(SurfacePreset.BuiltInMagnet());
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
            var copy = p.Clone();
            copy.Name = PresetEdits.FreeName(_ctrl.Session.Doc, p.Name);
            Add(copy);
        }

        private void Delete()
        {
            if (!(Current() is SurfacePreset p)) return;
            var s = _ctrl.Session;
            int used = s.Doc.Pieces.Count(x => Same(x.Surface, p.Name));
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

        // A copy is changed: the command compares it with the document's own.
        private void Change(Action<SurfacePreset> edit)
        {
            if (!(Current() is SurfacePreset p)) return;
            var after = p.Clone();
            edit(after);
            var change = PresetEdits.Change(_ctrl.Session.Doc, p.Name, after);
            if (change != null) _ctrl.Session.Execute(change);
        }

        private void OnName(string text)
        {
            if (!(Current() is SurfacePreset p)) return;
            string name = text.Trim();
            if (name != p.Name)
            {
                var s = _ctrl.Session;
                var other = s.Doc.FindSurface(name);
                string refused = name.Length == 0 ? "A surface needs a name"
                    : SurfaceRegistry.IsGameSurfaceName(name) ? $"The game already has a surface called '{name}'"
                    : other != null && other != p ? $"This map already has a surface called '{name}'"
                    : null;
                var rename = refused == null ? PresetEdits.Rename(s.Doc, p.Name, name) : null;
                if (rename != null)
                {
                    s.Execute(rename);
                    _selected = name;
                }
                else Toast.Show(refused ?? "A surface name can't have < or > or invisible characters", 4);
            }
            _name.SetTextWithoutNotify(_selected);
        }

        private void OnBase(int i)
        {
            if (i >= 0 && i < _bases.Count) Change(p => p.Base = _bases[i]);
        }

        private void ResetToDefault()
        {
            if (!(Current() is SurfacePreset p)) return;
            var magnet = SurfacePreset.BuiltInMagnet();
            magnet.Name = p.Name; // may differ in case
            var change = PresetEdits.Change(_ctrl.Session.Doc, p.Name, magnet);
            if (change != null) _ctrl.Session.Execute(change);
            else Toast.Show($"{p.Name} already has its default values", 2);
        }

        // One slider drag is one undo step.
        private void BeginGesture()
        {
            EndGesture();
            _gesture = _ctrl?.Session;
            _gesture?.BeginGesture();
        }

        private void EndGesture()
        {
            _gesture?.EndGesture();
            _gesture = null;
        }
    }
}
