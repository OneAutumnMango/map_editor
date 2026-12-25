using System;
using System.IO;
using System.Linq;
using Game.Levels;
using MapEditor.Discovery;
using MapEditor.Editor.UI;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Patches;
using UnityEngine;

namespace MapEditor.Editor
{
    /// <summary>
    /// Save, Save As, Load and New for the editor (E5 step 1), plus "Set active" (step 4). Save validates
    /// (<see cref="MapValidator"/>, then the id against the other maps with <see cref="MapFileRules"/>), writes
    /// atomically to <c>&lt;user maps&gt;/&lt;id&gt;.ssmap.json</c> and rescans the repository through the plugin, which
    /// also re-applies the ActiveMap and refreshes the online announce. Load and New replace the session and rebuild
    /// the level in place; with unsaved changes they, and closing the editor, need a second press (a toast says so).
    /// Assigns the <see cref="EditorUiActions"/> hooks.
    /// </summary>
    public sealed class MapFiles
    {
        private readonly EditorController _ctrl;
        private readonly ConfirmGate _confirm = new ConfirmGate(() => Time.unscaledTime);

        public MapFiles(EditorController ctrl)
        {
            _ctrl = ctrl;
            EditorUiActions.New = () => _ctrl.Defer("New", New);
            EditorUiActions.Load = e => _ctrl.Defer("Load", () => Load(e));
            EditorUiActions.Save = () => Save(saveAs: false);
            EditorUiActions.SaveAs = () => Save(saveAs: true);
            EditorUiActions.TestDrive = () => _ctrl.Defer("Test drive", () => _ctrl.Drive.Start(fromCursor: false));
            EditorUiActions.ClearTrail = () => _ctrl.Drive.ClearTrail();
            EditorUiActions.SetActive = SetActive;
        }

        /// <summary>True when the edited map is the configured ActiveMap.</summary>
        public bool IsActiveMap
        {
            get
            {
                var id = _ctrl.Session?.Doc?.Id;
                return id != null && string.Equals((Plugin.ActiveMap.Value ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase);
            }
        }

        // ------------------------------------------------------------ leave / new / load

        /// <summary>Closing the editor (toggle key) with unsaved changes: true on the second press within 4 s.</summary>
        public bool ConfirmLeave()
        {
            var s = _ctrl.Session;
            if (s == null || !s.Dirty || _confirm.Confirm("leave")) return true;
            Toast.Show($"Unsaved changes (kept while this level stays loaded). Press {Plugin.EditorToggleKey.Value} again to close the editor", 4);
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
            _ctrl.ReplaceSession(doc, null, build: false);
            Toast.Show("New map: the level is stock again, the start marker is at the car", 4);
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
            // A fresh copy: never the repository's object (it may be the ActiveMap's PendingMap).
            var doc = MapFileRules.Snapshot(entry.Doc);
            _ctrl.ReplaceSession(doc, entry.FilePath, build: true);
            if (!ReferenceEquals(InitLevelPatch.BuiltDoc, InitLevelPatch.EditorMap))
            {
                InitLevelPatch.SetEditorMap(null);
                Toast.Show($"Loaded '{doc.Name}', but it could not be built (see LogOutput.log); its pieces are shown live", 6);
                return;
            }
            Toast.Show($"Loaded '{doc.Name}' ({doc.Pieces.Count} pieces)" + (entry.FromUserFolder ? "" : ": a package map, use Save As to keep your own copy"), 4);
        }

        // ------------------------------------------------------------ save

        public void Save(bool saveAs)
        {
            var s = _ctrl.Session;
            if (_ctrl.Mode != EditorMode.Editing || s == null) return;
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

            if (string.IsNullOrWhiteSpace(doc.Name)) { Toast.Show("Can't save: the map needs a name", 5); return; }

            // Everything is checked before the document changes: Save As applies its new id only once accepted.
            var v = MapValidator.Validate(doc, HostExists());
            var errors = v.Issues.Where(i => i.IsError && !(saveAs && i.Path == "id")).ToList();
            if (errors.Count > 0)
            {
                Toast.Show("Can't save: " + string.Join("; ", errors.Take(2).Select(Friendly)) + (errors.Count > 2 ? $" (+{errors.Count - 2} more)" : ""), 6);
                foreach (var e in errors) Plugin.Log.LogWarning($"[Editor] save refused: {e}");
                return;
            }

            var refused = MapFileRules.CheckSaveTarget(id, userDir, origin, repoPath, File.Exists, out var target);
            if (refused != null) { Toast.Show("Can't save: " + refused, 6); return; }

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
                MapFileRules.WriteAtomic(target, json);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] saving '{id}' to {target} failed: {e}");
                Toast.Show($"Can't save: {e.Message}", 6);
                return;
            }
            if (id != doc.Id)
            {
                var before = MapMeta.From(doc);
                var after = MapMeta.From(doc);
                after.Id = id;
                s.Execute(new SetMeta(before, after)); // one undo step
            }
            doc.GameBuild = gameBuild;
            s.MarkSaved();
            _ctrl.SessionFile = target;
            Plugin.Log.LogInfo($"[Editor] saved '{doc.Id}' ({doc.Pieces.Count} pieces) to {target}");

            // Rescan (the Load list follows), re-apply the ActiveMap and refresh the host's announce.
            try { Plugin.Instance.Rescan("editor save"); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] rescan after save failed: {e}"); }

            bool listed = repo != null && repo.TryGet(doc.Id, out var entry) && MapFileRules.SamePath(entry.FilePath, target);
            string file = Path.GetFileName(target);
            if (!listed)
                Toast.Show($"Saved {file}, but the map scan did not list it (see LogOutput.log)", 6);
            else if (IsActiveMap)
                Toast.Show($"Saved '{doc.Name}' to {file}. It is the ActiveMap: normal races on {doc.Host} load this version", 6);
            else
                Toast.Show($"Saved '{doc.Name}' to {file}. Click 'Set active' to race it in normal races on {doc.Host}", 6);
        }

        /// <summary>Makes the saved map the ActiveMap (the config's General.ActiveMap), so normal races load it.</summary>
        public void SetActive()
        {
            var s = _ctrl.Session;
            if (s == null) return;
            var id = s.Doc.Id;
            if (_ctrl.SessionFile == null || s.Dirty)
            {
                Toast.Show("Save the map first: the ActiveMap loads the saved file", 4);
                return;
            }
            var repo = MapRepository.Instance;
            if (repo == null || !repo.TryGet(id, out var entry) || !MapFileRules.SamePath(entry.FilePath, _ctrl.SessionFile))
            {
                Toast.Show($"'{id}' is not in the map list as this file; save it again", 4);
                return;
            }
            if (IsActiveMap)
            {
                Toast.Show($"'{s.Doc.Name}' is already the ActiveMap", 3);
                return;
            }
            Plugin.ActiveMap.Value = id; // SettingChanged re-applies it (PendingMap, online announce); BepInEx saves the cfg
            Plugin.Log.LogInfo($"[Editor] ActiveMap set to '{id}'");
            Toast.Show($"ActiveMap is now '{s.Doc.Name}': normal races on {s.Doc.Host} load it (from the next race or level load)", 6);
        }

        // ------------------------------------------------------------ helpers

        private static Func<string, bool> HostExists()
        {
            var levels = LevelManager.instance != null ? LevelManager.instance.levels : null;
            if (levels == null || levels.Length == 0) return null; // not known: accept, as the repository does
            return name => levels.Any(l => l != null && l.name == name);
        }

        private static string Friendly(ValidationIssue i)
        {
            switch (i.Path)
            {
                case "markers.start": return "set a Start marker (Mode: Start)";
                case "markers.finish": return "set a Finish marker (Mode: Finish)";
                case "id": return "the Id is not valid (3 to 64 characters: a-z, 0-9, '.', '-', '_')";
                default: return $"{i.Path}: {i.Message}";
            }
        }
    }
}
