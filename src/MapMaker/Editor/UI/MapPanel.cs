using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Levels;
using MapMaker.Discovery;
using MapMaker.Format;
using MapMaker.Format.Editing;
using MapMaker.Menu;
using MapMaker.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// What the map panel's file and test buttons do (assigned by <see cref="MapFiles"/>, E5); while one is null its
    /// button shows a toast. <see cref="Save"/> is also Ctrl+S.
    /// </summary>
    public static class EditorUiActions
    {
        public static Action New, Save, SaveAs, TestDrive, DriveHere, Validate, ResetAuthorTime, ClearTrail, Export, Share, Exit;
        public static Action<MapEntry> Load;
        public static Action<Level> ChangeScenery;

        internal static void Run(Action a, string what)
        {
            if (a == null) { Toast.Show($"{what} is not available yet"); return; }
            UiKit.Safe(what, a);
        }
    }

    /// <summary>
    /// Top panel: name, id (auto from the name via <see cref="MapIds"/> until edited by hand), author, version and
    /// death depth, laps, description (each committed as one <see cref="SetMeta"/>), a dirty marker; New, Load (maps for this host),
    /// Scenery (the host level), Save, Save As, Exit; the cursor mode switch; grid and angle snap toggles with their steps; death plane view, Reset time, Clear replay, Export, Share; Test drive, Drive from here, Validate.
    /// </summary>
    public sealed class MapPanel
    {
        public const float Height = 134;

        private readonly TMP_InputField _name, _id, _author, _version, _depth, _description;
        private readonly TextMeshProUGUI _dirty, _gridSize, _angleStep, _laps;
        private readonly TMP_Dropdown _load, _scenery;
        private Level[] _sceneryLevels;
        private string _sceneryHost; // the host the dropdown shows; null: set it again
        private readonly Button _scale, _start, _finish, _podium, _grid, _angle, _deathPlane;
        private readonly List<MapEntry> _loadEntries = new List<MapEntry>();
        private IReadOnlyList<MapEntry> _loadSource;
        private EditorController _ctrl;

        public MapPanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "MapPanel", UiKit.PanelColor);
            UiKit.Anchor(bg.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(-16, Height));
            UiKit.Column(bg.gameObject, 6, 8);

            // Row 1: metadata.
            var r1 = UiKit.Row(bg.transform, "Meta", 32, 10).transform;
            var title = UiKit.Text(r1, "MAP", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            title.fontStyle = FontStyles.Bold;
            UiKit.Size(title.gameObject, UiKit.LabelWidth(title, "MAP", 12), -1);
            Label(r1, "Name");
            _name = UiKit.Input(r1, "Map name", OnName);
            Label(r1, "Id");
            _id = UiKit.Input(r1, "auto", OnId, 200);
            Label(r1, "Author");
            _author = UiKit.Input(r1, "Author", s => Meta(m => m.Author = s.Trim()), 160);
            Label(r1, "Version");
            _version = UiKit.Input(r1, "1.0.0", s => Meta(m => m.Version = s.Trim()), 90);
            Label(r1, "Depth");
            _depth = UiKit.Input(r1, "-50", OnDepth, 80, 30, TMP_InputField.ContentType.DecimalNumber);
            Label(r1, "Laps");
            UiKit.Button(r1, "-", () => StepLaps(-1), 30);
            _laps = UiKit.Text(r1, "1", 17, TextAlignmentOptions.Midline);
            UiKit.Size(_laps.gameObject, 24, -1);
            UiKit.Button(r1, "+", () => StepLaps(1), 30);
            _dirty = UiKit.Text(r1, "", 17, TextAlignmentOptions.MidlineRight);
            UiKit.Size(_dirty.gameObject, 110, -1);

            // Row 2: files, mode, snaps.
            var r2 = UiKit.Row(bg.transform, "Tools", 32, 6).transform;
            UiKit.Button(r2, "New", () => EditorUiActions.Run(EditorUiActions.New, "New"), 70);
            _load = UiKit.Dropdown(r2, "Load", OnLoadPicked, 190);
            UiKit.WidenList(_load, 230);
            Label(r2, "Scenery");
            _scenery = UiKit.Dropdown(r2, "Scenery", OnSceneryPicked, 150);
            UiKit.Button(r2, "Save", () => EditorUiActions.Run(EditorUiActions.Save, "Save"), 70);
            UiKit.Button(r2, "Save As", () => EditorUiActions.Run(EditorUiActions.SaveAs, "Save As"), 90);
            UiKit.Button(r2, "Exit", () => EditorUiActions.Run(EditorUiActions.Exit, "Exit"), 70);
            Gap(r2);
            Label(r2, "Mode");
            _scale = UiKit.Button(r2, "Scale", () => WithCursor(c => c.Mode = c.Mode == CursorMode.Scale ? CursorMode.Select : CursorMode.Scale), 70);
            _start = UiKit.Button(r2, "Start", () => ToggleMarker(CursorMode.MarkerStart), 70);
            _finish = UiKit.Button(r2, "Finish", () => ToggleMarker(CursorMode.MarkerFinish), 70);
            _podium = UiKit.Button(r2, "Podium", () => ToggleMarker(CursorMode.MarkerPodium), 70);
            Gap(r2);
            _grid = UiKit.Button(r2, "Grid", () => WithCursor(c => c.GridOn = !c.GridOn), 64);
            var gs = UiKit.Button(r2, "1 m", () => WithCursor(c => c.StepGridSize(c.GridSize >= PlacementCursor.GridSizes.Last() ? -99 : 1)), 70);
            _gridSize = gs.GetComponentInChildren<TextMeshProUGUI>();
            _angle = UiKit.Button(r2, "Angle", () => WithCursor(c => c.AngleOn = !c.AngleOn), 70);
            var st = UiKit.Button(r2, "15°", () => WithCursor(NextAngle), 60);
            _angleStep = st.GetComponentInChildren<TextMeshProUGUI>();
            Gap(r2);
            UiKit.Button(r2, $"Surfaces ({Plugin.PresetPanelKey.Value})", () => EditorCanvas.Instance.TogglePresets(), 130);

            // Row 3: description, view tools, test (row 2 has no room for the test buttons at 16:10 or 4:3).
            var r3 = UiKit.Row(bg.transform, "Extra", 32, 6).transform;
            Label(r3, "Description");
            _description = UiKit.Input(r3, "Shown on Edit Map", OnDescription);
            _description.characterLimit = MapValidator.MaxDescriptionLength;
            _deathPlane = UiKit.Button(r3, "Death plane", () => WithCursor(c => c.DeathPlaneShown = !c.DeathPlaneShown), 120);
            UiKit.Button(r3, "Reset time", () => EditorUiActions.Run(EditorUiActions.ResetAuthorTime, "Reset time"), 110);
            UiKit.Button(r3, "Clear replay", () => EditorUiActions.Run(EditorUiActions.ClearTrail, "Clear replay"), 120);
            UiKit.Button(r3, "Export", () => EditorUiActions.Run(EditorUiActions.Export, "Export"), 90);
            UiKit.Button(r3, "Share", () => EditorUiActions.Run(EditorUiActions.Share, "Share"), 80);
            Gap(r3);
            var test = UiKit.Button(r3, "Test drive", () => EditorUiActions.Run(EditorUiActions.TestDrive, "Test drive"), 120);
            ((Image)test.targetGraphic).color = new Color(0.16f, 0.45f, 0.25f, 1f);
            var here = UiKit.Button(r3, $"Drive from here ({Plugin.EditorTestDriveKey.Value})",
                () => EditorUiActions.Run(EditorUiActions.DriveHere, "Drive from here"), 170);
            ((Image)here.targetGraphic).color = ((Image)test.targetGraphic).color;
            UiKit.Button(r3, "Validate", () => EditorUiActions.Run(EditorUiActions.Validate, "Validate"), 90);
        }

        private static void Label(Transform row, string text)
        {
            var t = UiKit.Text(row, text, 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            t.overflowMode = TextOverflowModes.Overflow; // labels are never truncated (fix round 1)
            UiKit.Size(t.gameObject, UiKit.LabelWidth(t, text), -1);
        }

        private static void Gap(Transform row) => UiKit.Size(UiKit.Rect(row, "Gap").gameObject, 14, -1);

        // ------------------------------------------------------------ lifecycle

        public void OnShow(EditorController ctrl)
        {
            _ctrl = ctrl;
            RefreshLoadList(force: true);
            Refresh();
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            if (ctrl.Input.Save) EditorUiActions.Run(EditorUiActions.Save, "Save");
            RefreshLoadList(force: false);
            Refresh();
        }

        private void Refresh()
        {
            var doc = _ctrl?.Session?.Doc;
            if (doc != null)
            {
                UiKit.SetField(_name, doc.Name);
                UiKit.SetField(_id, doc.Id);
                UiKit.SetField(_author, doc.Author);
                UiKit.SetField(_version, doc.Version);
                UiKit.SetField(_depth, doc.DeathDepth.ToString("0.##", CultureInfo.InvariantCulture));
                var description = doc.Description ?? "";
                if (description.Length > MapValidator.MaxDescriptionLength) description = description.Substring(0, MapValidator.MaxDescriptionLength);
                UiKit.SetField(_description, description);
                _laps.text = doc.Laps.ToString(CultureInfo.InvariantCulture);
                bool dirty = _ctrl.Session.Dirty;
                _dirty.text = dirty ? "* unsaved" : "saved";
                _dirty.color = dirty ? UiKit.Accent : UiKit.DimText;
                RefreshScenery(doc.Host);
            }
            var c = _ctrl?.Placement;
            if (c == null) return;
            UiKit.SetOn(_scale, c.Mode == CursorMode.Scale);
            UiKit.SetOn(_start, c.Mode == CursorMode.MarkerStart);
            UiKit.SetOn(_finish, c.Mode == CursorMode.MarkerFinish);
            UiKit.SetOn(_podium, c.Mode == CursorMode.MarkerPodium);
            UiKit.SetOn(_deathPlane, c.DeathPlaneShown);
            UiKit.SetOn(_grid, c.GridOn);
            UiKit.SetOn(_angle, c.AngleOn);
            if (_gridSize) _gridSize.text = c.GridSize.ToString("0.##", CultureInfo.InvariantCulture) + " m";
            if (_angleStep) _angleStep.text = c.AngleStep.ToString("0.#", CultureInfo.InvariantCulture) + "°";
        }

        // ------------------------------------------------------------ cursor settings

        // Pressing the held marker's button again drops it.
        private void ToggleMarker(CursorMode m) => WithCursor(c => { if (c.Mode == m) c.Drop(); else c.Mode = m; });

        private void WithCursor(Action<PlacementCursor> a)
        {
            var c = _ctrl?.Placement;
            if (c != null) a(c);
        }

        private static void NextAngle(PlacementCursor c)
        {
            var steps = PlacementCursor.AngleSteps;
            int i = Array.IndexOf(steps, c.AngleStep);
            c.AngleStep = steps[(i + 1) % steps.Length];
        }

        // ------------------------------------------------------------ metadata

        private void Meta(Action<MapMeta> change)
        {
            var s = _ctrl?.Session;
            if (s == null) return;
            var before = MapMeta.From(s.Doc);
            var after = MapMeta.From(s.Doc);
            change(after);
            if (before.Name == after.Name && before.Id == after.Id && before.Author == after.Author &&
                before.Version == after.Version && before.DeathDepth.Equals(after.DeathDepth) &&
                before.Description == after.Description && before.Laps == after.Laps) return;
            s.Execute(new SetMeta(before, after));
        }

        private void OnDescription(string text)
        {
            var s = _ctrl?.Session;
            if (s == null || text.Trim() == (s.Doc.Description ?? "")) return;
            Meta(m => m.Description = text.Trim());
        }

        private void StepLaps(int by) => Meta(m => m.Laps = Mathf.Clamp(m.Laps + by, 1, MapValidator.MaxLaps));

        private void OnName(string name)
        {
            var s = _ctrl?.Session;
            if (s == null) return;
            name = name.Trim();
            if (name.Length == 0) { Toast.Show("The map needs a name"); _name.SetTextWithoutNotify(s.Doc.Name ?? ""); return; }
            bool auto = IdIsAuto(s.Doc);
            Meta(m =>
            {
                m.Name = name;
                if (auto) m.Id = MapIds.FromName(name, OtherIds(s.Doc.Id));
            });
        }

        private void OnId(string id)
        {
            var s = _ctrl?.Session;
            if (s == null) return;
            id = id.Trim();
            if (id.Length == 0) id = MapIds.FromName(s.Doc.Name, OtherIds(s.Doc.Id));
            if (!MapValidator.IsValidId(id))
            {
                Toast.Show($"'{id}' is not a valid map id (3 to 64 characters: lowercase letters, digits, '.', '-', '_')", 5);
                _id.SetTextWithoutNotify(s.Doc.Id ?? "");
                return;
            }
            Meta(m => m.Id = id);
        }

        private void OnDepth(string text)
        {
            var s = _ctrl?.Session;
            if (s == null) return;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || float.IsNaN(d) || float.IsInfinity(d))
            {
                _depth.SetTextWithoutNotify(s.Doc.DeathDepth.ToString("0.##", CultureInfo.InvariantCulture));
                return;
            }
            Meta(m => m.DeathDepth = d);
        }

        // The id follows the name while it is the placeholder or exactly what the name would give, and the map is
        // not one of the saved maps (renaming a saved map keeps its file).
        private static bool IdIsAuto(MapDocument doc)
        {
            if (string.IsNullOrEmpty(doc.Id) || doc.Id == "untitled") return true;
            var repo = MapRepository.Instance;
            if (repo != null && repo.TryGet(doc.Id, out _)) return false;
            return doc.Id == MapIds.FromName(doc.Name, OtherIds(doc.Id));
        }

        private static IEnumerable<string> OtherIds(string self)
        {
            var repo = MapRepository.Instance;
            if (repo == null) return Array.Empty<string>();
            return repo.Maps.Select(m => m.Doc?.Id).Where(id => id != null && !string.Equals(id, self, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // ------------------------------------------------------------ scenery

        private void RefreshScenery(string host)
        {
            if (!_scenery) return;
            var levels = CustomLevels.Stock();
            if (levels == null) return;
            if (!ReferenceEquals(levels, _sceneryLevels))
            {
                _sceneryLevels = levels;
                _sceneryHost = null;
                _scenery.ClearOptions();
                _scenery.AddOptions(levels.Select(l => new TMP_Dropdown.OptionData(l ? l.name : "?")).ToList());
            }
            if (host == _sceneryHost) return;
            _sceneryHost = host;
            var current = CustomLevels.StockHost(host);
            if (current != null) _scenery.SetValueWithoutNotify(Array.IndexOf(levels, current));
            _scenery.RefreshShownValue();
        }

        private void OnSceneryPicked(int i)
        {
            _sceneryHost = null; // show the current host again until the level really changes
            if (_sceneryLevels == null || i < 0 || i >= _sceneryLevels.Length) return;
            if (EditorUiActions.ChangeScenery == null) { Toast.Show("Scenery is not available yet"); return; }
            var level = _sceneryLevels[i];
            UiKit.Safe("scenery", () => EditorUiActions.ChangeScenery(level));
        }

        // ------------------------------------------------------------ load list

        private void RefreshLoadList(bool force)
        {
            if (!_load) return;
            var repo = MapRepository.Instance;
            var src = repo?.Maps;
            if (!force && ReferenceEquals(src, _loadSource)) return;
            _loadSource = src;
            _loadEntries.Clear();
            var options = new List<TMP_Dropdown.OptionData> { new TMP_Dropdown.OptionData("Load...") };
            try
            {
                var def = LiveScene.LevelDef();
                if (src != null)
                    foreach (var e in src.Where(e => e?.Doc != null && InitLevelPatch.IsHostLevel(e.Doc.Host, def)).OrderBy(e => e.Doc.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        _loadEntries.Add(e);
                        options.Add(new TMP_Dropdown.OptionData($"{e.Doc.Name} ({e.Doc.Id})"));
                    }
            }
            catch (Exception ex) { UiKit.LogOnce("loadList", $"[Editor] listing maps for this level failed (logged once): {ex.Message}"); }
            if (_loadEntries.Count == 0) options.Add(new TMP_Dropdown.OptionData("(no maps for this level)"));
            _load.ClearOptions();
            _load.AddOptions(options);
            _load.SetValueWithoutNotify(0);
        }

        private void OnLoadPicked(int i)
        {
            _load.SetValueWithoutNotify(0);
            if (i <= 0 || i > _loadEntries.Count) return;
            var entry = _loadEntries[i - 1];
            if (EditorUiActions.Load == null) { Toast.Show("Load is not available yet"); return; }
            UiKit.Safe("load", () => EditorUiActions.Load(entry));
        }
    }
}
