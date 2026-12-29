using System;
using System.IO;
using System.Linq;
using BepInEx;
using Game.Levels;
using MapMaker.Discovery;
using MapMaker.Editor.UI;
using MapMaker.Format;
using MapMaker.Format.Editing;
using MapMaker.Format.Export;
using MapMaker.Format.Records;
using MapMaker.Patches;
using UnityEngine;

namespace MapMaker.Editor
{
    /// <summary>
    /// Save, Save As, Load and New for the editor (E5 step 1). Save validates
    /// (<see cref="MapValidator"/>, then the id against the other maps with <see cref="MapFileRules"/>), writes
    /// atomically to <c>&lt;user maps&gt;/&lt;id&gt;.ssmap.json</c> and rescans the repository through the plugin, which
    /// also points the pending map at the new document and refreshes the online announce. Load and New replace the
    /// session and rebuild the level in place; with unsaved changes they, and Exit, need a second press (a toast says so).
    /// Assigns the <see cref="EditorUiActions"/> hooks.
    /// </summary>
    public sealed class MapFiles
    {
        private readonly EditorController _ctrl;
        private readonly ConfirmGate _confirm = new ConfirmGate(() => Time.unscaledTime);

        // 0.5 s minimum: a double click must not overwrite a map.
        private readonly ConfirmGate _overwrite = new ConfirmGate(() => Time.unscaledTime, minDelay: 0.5);

        public MapFiles(EditorController ctrl)
        {
            _ctrl = ctrl;
            EditorUiActions.New = () => _ctrl.Defer("New", New);
            EditorUiActions.Load = e => _ctrl.Defer("Load", () => Load(e));
            EditorUiActions.Save = () => Save(saveAs: false);
            EditorUiActions.SaveAs = () => Save(saveAs: true);
            EditorUiActions.TestDrive = () => _ctrl.Defer("Test drive", () => _ctrl.Drive.Start(fromCursor: false));
            EditorUiActions.DriveHere = () => _ctrl.Defer("Drive from here", () => _ctrl.Drive.Start(fromCursor: true));
            EditorUiActions.Validate = () => _ctrl.Defer("Validate", Validate);
            EditorUiActions.ClearTrail = () => _ctrl.Drive.ClearTrail();
            EditorUiActions.ResetAuthorTime = () => _ctrl.Defer("Reset author time", ResetAuthorTime);
            EditorUiActions.Export = () => _ctrl.Defer("Export", Export);
            EditorUiActions.Share = () => _ctrl.Defer("Share", Share);
            EditorUiActions.Exit = () => _ctrl.Defer("Exit", () => _ctrl.ExitToMainMenu());
            EditorUiActions.ChangeScenery = level => _ctrl.Defer("Scenery", () => ChangeScenery(level));
        }

        // ------------------------------------------------------------ autosave

        private EditSession _timed;      // the session the 60 s run for
        private double _autosaveLast;    // when it was last clean or autosaved
        private EditSession _autosaveOf; // the session _autosaveFile belongs to
        private string _autosaveFile;
        private bool _autosaveFailed;

        /// <summary>Called every frame while the editor is open.</summary>
        public void AutosaveTick()
        {
            var s = _ctrl.Session;
            if (s == null) return;
            if (!ReferenceEquals(s, _timed) || !s.Dirty)
            {
                _timed = s;
                _autosaveLast = Time.unscaledTimeAsDouble;
                return;
            }
            if (MapFileRules.AutosaveDue(Time.unscaledTimeAsDouble, _autosaveLast, s.Dirty)) Autosave();
        }

        /// <summary>
        /// Writes the unsaved changes to the autosave folder now, if there are any. Also called wherever the session
        /// is about to go. Never throws and never touches a map file.
        /// </summary>
        public void Autosave()
        {
            try
            {
                var s = _ctrl.Session;
                if (s == null || !s.Dirty) return;
                _autosaveLast = Time.unscaledTimeAsDouble; // also after a failure: the next try is in 60 s
                Adopt(s, Autosaves.Write(MapRepository.UserMapsDir, s.Doc, _ctrl.SessionFile, OwnedAutosave(s)));
                _autosaveFailed = false;
            }
            catch (Exception e)
            {
                if (_autosaveFailed) return;
                _autosaveFailed = true;
                Plugin.Log.LogError($"[Editor] autosave failed: {e}");
            }
        }

        /// <summary>The autosave <paramref name="s"/> wrote or was recovered from; null for none.</summary>
        internal string OwnedAutosave(EditSession s) => ReferenceEquals(s, _autosaveOf) ? _autosaveFile : null;

        /// <summary>Makes <paramref name="file"/> the autosave of <paramref name="s"/>: rewritten by it, deleted by its save.</summary>
        internal void Adopt(EditSession s, string file)
        {
            _autosaveOf = s;
            _autosaveFile = file;
        }

        // ------------------------------------------------------------ leave / new / load

        /// <summary>Exit with unsaved changes: true on the second press within 4 s.</summary>
        public bool ConfirmLeave()
        {
            var s = _ctrl.Session;
            if (s == null || !s.Dirty || _confirm.Confirm("leave")) return true;
            Toast.Show("Unsaved changes: press Exit again within 4 s to discard them", 4);
            return false;
        }

        public void New()
        {
            var s = _ctrl.Session;
            if (_ctrl.Mode != EditorMode.Editing || s == null) return;
            if (s.Dirty && !_confirm.Confirm("new"))
            {
                Toast.Show("Unsaved changes: press New again within 4 s to discard them", 4);
                return;
            }
            var doc = _ctrl.CreateNewDoc();
            _ctrl.ReplaceSession(doc, null, build: true); // built even when empty: that hides the host track
            Toast.Show("New map: empty scenery, the start marker is at the car", 4);
        }

        public void Load(MapEntry entry)
        {
            var s = _ctrl.Session;
            if (_ctrl.Mode != EditorMode.Editing || s == null || entry?.Doc == null) return;
            if (s.Dirty && !_confirm.Confirm("load:" + entry.FilePath))
            {
                Toast.Show($"Unsaved changes: pick '{entry.Doc.Name}' again within 4 s to discard them and load it", 4);
                return;
            }
            if (!InitLevelPatch.IsHostLevel(entry.Doc.Host, LiveScene.LevelDef()))
            {
                Toast.Show($"'{entry.Doc.Name}' is for level '{entry.Doc.Host}', not this one", 4);
                return;
            }
            // A fresh copy: never the repository's object (it may be the PendingMap).
            var doc = MapFileRules.Snapshot(entry.Doc);
            _ctrl.ReplaceSession(doc, entry.FilePath, build: true, focus: true); // the map may be far from the cursor
            if (!ReferenceEquals(InitLevelPatch.BuiltDoc, InitLevelPatch.EditorMap))
            {
                InitLevelPatch.SetEditorMap(null);
                Toast.Show($"Loaded '{doc.Name}', but it could not be built (see LogOutput.log); its pieces are shown live", 6);
                return;
            }
            Toast.Show($"Loaded '{doc.Name}' ({doc.Pieces.Count} pieces)" + (entry.FromUserFolder ? "" : ": a package map, use Save As to keep your own copy"), 4);
        }

        /// <summary>Reopens the map on another level, keeping its file; it comes back unsaved.</summary>
        public void ChangeScenery(Level level)
        {
            var s = _ctrl.Session;
            if (level == null) return;
            if (_ctrl.Mode != EditorMode.Editing || s == null)
            {
                Toast.Show("Can't change the scenery: the editor is not editing (finish the test drive first)", 5);
                return;
            }
            if (InitLevelPatch.IsHostLevel(level.name, LiveScene.LevelDef())) return;
            Autosave(); // the new session takes the autosave over
            var reason = Menu.EditorLauncher.Relaunch(MapFileRules.WithHost(s.Doc, level.name), _ctrl.SessionFile, true, level,
                OwnedAutosave(s));
            if (reason != null) Toast.Show($"Can't change the scenery: {reason}", 5);
        }

        // ------------------------------------------------------------ save

        private void Validate()
        {
            if (!_ctrl.Drive.Validate(out var refusal)) Toast.Show($"Can't validate: {refusal}", 5);
        }

        /// <summary>Deletes the saved map's author time and ghosts, on the second press within 4 s.</summary>
        private void ResetAuthorTime()
        {
            var s = _ctrl.Session;
            if (_ctrl.Mode != EditorMode.Editing || s == null) return;
            var doc = s.Doc;
            string file = _ctrl.SessionFile;
            if (doc.AuthorTimeMs <= 0) { Toast.Show("This map has no author time", 4); return; }
            if (s.Dirty || file == null) { Toast.Show("Can't reset the author time: save first", 5); return; }
            if (!_confirm.Confirm("resetAuthorTime:" + file))
            {
                Toast.Show("Press Reset time again within 4 s to delete the author time and its ghost", 4);
                return;
            }
            int ms = doc.AuthorTimeMs;
            string layout = doc.AuthorLayout;
            doc.AuthorTimeMs = 0;
            doc.AuthorLayout = "";
            if (!Save(saveAs: false)) // e.g. a package map: nothing changes
            {
                doc.AuthorTimeMs = ms;
                doc.AuthorLayout = layout;
                return;
            }
            try { MapFileRules.DeleteAuthorGhosts(_ctrl.SessionFile); }
            catch (Exception e) { Plugin.Log.LogWarning($"[Editor] deleting the author ghosts of '{doc.Id}' failed: {e.Message}"); }
            GhostRecords.Reload();
            Plugin.Log.LogInfo($"[Editor] author time of '{doc.Id}' reset (was {ms} ms)");
            Toast.Show("Author time reset: Validate sets a new one", 5);
        }

        /// <summary>Copies the saved map to its own folder and opens it.</summary>
        private void Share()
        {
            var s = _ctrl.Session;
            if (_ctrl.Mode != EditorMode.Editing || s == null) return;
            if (s.Dirty || _ctrl.SessionFile == null) { Toast.Show("Can't share: save first", 5); return; }
            try
            {
                string folder = MapShare.Write(Path.Combine(Paths.ConfigPath, "MapMaker", "share"), s.Doc, _ctrl.SessionFile);
                Plugin.Log.LogInfo($"[Editor] shared '{s.Doc.Id}' to {folder}");
                Toast.Show($"Send the files in BepInEx/config/MapMaker/share/{s.Doc.Id} to a friend: they go in their maps folder", 8);
                Application.OpenURL(new Uri(folder).AbsoluteUri);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] sharing '{s.Doc.Id}' failed: {e}");
                Toast.Show($"Can't share: {e.Message}", 6);
            }
        }

        private bool _exporting;

        /// <summary>Writes the saved map as a Thunderstore zip. The icon takes a frame to render.</summary>
        private void Export()
        {
            var s = _ctrl.Session;
            if (_exporting || _ctrl.Mode != EditorMode.Editing || s == null) return;
            string mapFile = _ctrl.SessionFile;
            if (s.Dirty || mapFile == null) { Toast.Show("Can't export: save first", 5); return; }
            if (MapFileRules.IsUnfinished(s.Doc)) { Toast.Show("Can't export: the map has no finish marker", 5); return; }
            var doc = MapFileRules.Snapshot(s.Doc); // later edits don't reach the zip
            _exporting = true;
            Plugin.Instance.StartCoroutine(Menu.MapPreview.RenderIcon(doc, icon =>
            {
                _exporting = false;
                WriteExport(doc, mapFile, icon);
            }));
        }

        private static void WriteExport(MapDocument doc, string mapFile, byte[] icon)
        {
            try
            {
                string dependency = Plugin.ExportModDependency.Value;
                string zip = ThunderstorePackage.ZipName(doc);
                string path = Path.Combine(Paths.ConfigPath, "MapMaker", "export", zip);
                ThunderstorePackage.Write(path, doc, mapFile, icon, dependency);
                Plugin.Log.LogInfo($"[Editor] exported '{doc.Id}' to {path}");
                Toast.Show($"Exported {zip} to BepInEx/config/MapMaker/export" +
                           (string.IsNullOrWhiteSpace(dependency) ? ". Add the MapMaker dependency to manifest.json before uploading" : ""), 8);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] export of '{doc.Id}' failed: {e}");
                Toast.Show($"Can't export: {e.Message}", 6);
            }
        }

        /// <summary>False when nothing was written. <paramref name="validated"/>: also during the test drive that validated the map.</summary>
        public bool Save(bool saveAs, bool validated = false)
        {
            var s = _ctrl.Session;
            if (s == null || !(_ctrl.Mode == EditorMode.Editing || (validated && _ctrl.Mode == EditorMode.TestDrive))) return false;
            var repo = MapRepository.Instance;
            string userDir = MapRepository.UserMapsDir;
            Func<string, string> repoPath = id => repo != null && repo.TryGet(id, out var e) ? e.FilePath : null;
            string origin = _ctrl.SessionFile;

            var doc = s.Doc;
            string id = doc.Id;
            if (saveAs)
            {
                var ids = repo?.Maps.Select(m => m.Doc?.Id) ?? Enumerable.Empty<string>();
                id = MapFileRules.SaveAsId(doc, userDir, origin, ids, File.Exists);
                origin = null; // a new file
            }

            if (string.IsNullOrWhiteSpace(doc.Name)) { Toast.Show("Can't save: the map needs a name", 5); return false; }

            // Everything is checked before the document changes: Save As applies its new id only once accepted.
            var v = MapValidator.Validate(doc, HostExists());
            var errors = MapFileRules.SaveBlockingErrors(v, saveAs);
            if (errors.Count > 0)
            {
                Toast.Show("Can't save: " + string.Join("; ", errors.Take(2).Select(Friendly)) + (errors.Count > 2 ? $" (+{errors.Count - 2} more)" : ""), 6);
                foreach (var e in errors) Plugin.Log.LogWarning($"[Editor] save refused: {e}");
                return false;
            }

            var refused = MapFileRules.CheckSaveTarget(id, userDir, origin, repoPath, File.Exists, out var target);
            string replaced = null; // another map the user has agreed to overwrite
            if (refused != null)
            {
                replaced = MapFileRules.OverwriteTarget(id, userDir, origin, repoPath, File.Exists);
                if (replaced == null) { Toast.Show("Can't save: " + refused, 6); return false; }
                if (!_overwrite.Confirm("overwrite:" + replaced))
                {
                    string other = repo != null && repo.TryGet(id, out var o) ? o.Doc?.Name : null;
                    Toast.Show($"Warning: this would overwrite a different map, '{other ?? Path.GetFileName(replaced)}'. Press Save again within 4 s to replace it", 4);
                    return false;
                }
                target = replaced;
            }

            // Write a copy carrying the new id (and the build stamp); the edited document changes only after the
            // write succeeded, so a failed save leaves it exactly as it was.
            string gameBuild = string.IsNullOrEmpty(doc.GameBuild) ? Application.buildGUID : doc.GameBuild;
            try
            {
                var copy = MapFileRules.Snapshot(doc);
                copy.Id = id;
                copy.GameBuild = gameBuild;
                string json = MapSerializer.Save(copy);
                MapSerializer.Load(json); // what is written must load back
                if (MapFileRules.TooLarge(json))
                {
                    Toast.Show($"Can't save: the map is over {MapFileScanner.MaxFileBytes / (1024 * 1024)} MB and could not be loaded again; remove some pieces", 8);
                    return false;
                }
                if (replaced != null) // recoverable: it moves to maps/deleted/ with its author ghost
                    Plugin.Log.LogInfo($"[Editor] overwriting '{id}': the old map moved to {MapFileRules.Delete(replaced, userDir, id)}");
                MapFileRules.WriteAtomic(target, json);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] saving '{id}' to {target} failed: {e}");
                Toast.Show($"Can't save: {e.Message}", 6);
                return false;
            }
            if (id != doc.Id)
            {
                var before = MapMeta.From(doc);
                var after = MapMeta.From(doc);
                after.Id = id;
                s.Execute(new SetMeta(before, after)); // one undo step
            }
            doc.GameBuild = gameBuild;
            // Save As or a new id: authorTimeMs is in the file, its ghost has to follow.
            try { MapFileRules.CopyAuthorGhost(_ctrl.SessionFile, target, doc); }
            catch (Exception e) { Plugin.Log.LogWarning($"[Editor] copying the author ghost to '{id}' failed: {e.Message}"); }
            s.MarkSaved();
            _ctrl.SessionFile = target;
            try { Autosaves.Delete(OwnedAutosave(s)); Adopt(s, null); }
            catch (Exception e) { Plugin.Log.LogWarning($"[Editor] deleting the autosave after saving failed: {e.Message}"); }
            Plugin.Log.LogInfo($"[Editor] saved '{doc.Id}' ({doc.Pieces.Count} pieces) to {target}");

            // Rescan (the Load list and level select follow) and refresh the host's announce.
            try { Plugin.Instance.Rescan("editor save"); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] rescan after save failed: {e}"); }

            bool listed = repo != null && repo.TryGet(doc.Id, out var entry) && MapFileRules.SamePath(entry.FilePath, target);
            string file = Path.GetFileName(target);
            if (!listed)
                Toast.Show($"Saved {file}, but the map scan did not list it (see LogOutput.log)", 6);
            else if (MapFileRules.IsUnfinished(doc))
                Toast.Show("Saved (unfinished: no finish marker, not playable yet)", 5);
            else
                Toast.Show($"Saved '{doc.Name}' to {file}. Play it from the Time Trial or Classic level select", 6);
            return true;
        }

        // ------------------------------------------------------------ helpers

        private static Func<string, bool> HostExists()
        {
            var levels = Menu.CustomLevels.Stock();
            if (levels == null || levels.Length == 0) return null; // not known: accept, as the repository does
            return name => levels.Any(l => l != null && l.name == name);
        }

        private static string Friendly(ValidationIssue i)
        {
            switch (i.Path)
            {
                case "markers.start": return "set a Start marker (press Start / Finish in the Map panel)";
                case "id": return "the Id is not valid (3 to 64 characters: a-z, 0-9, '.', '-', '_')";
                default: return $"{i.Path}: {i.Message}";
            }
        }
    }
}
