using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MapMaker.Format.Records;

namespace MapMaker.Format.Editing
{
    /// <summary>
    /// The editor's save rules, kept free of Unity so they can be unit tested: where a map id is saved, whether that
    /// file may be written, the Save As id, the atomic write and the build snapshot.
    /// </summary>
    public static class MapFileRules
    {
        public const string Extension = MapFileScanner.Extension;

        // Windows device names: "con.ssmap.json" cannot be created (the part before the first dot counts).
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "con", "prn", "aux", "nul",
            "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
            "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
        };

        /// <summary>True when <paramref name="id"/> would name a Windows device file.</summary>
        public static bool IsReservedName(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int dot = id.IndexOf('.');
            return Reserved.Contains(dot < 0 ? id : id.Substring(0, dot));
        }

        public static string FileNameFor(string id) => id + Extension;

        /// <summary>The user-folder file for <paramref name="id"/>.</summary>
        public static string TargetPath(string userDir, string id) => Path.Combine(userDir, FileNameFor(id));

        /// <summary>
        /// The autosave file for <paramref name="id"/>, in a subfolder the map scan never reads. An id that cannot
        /// name a file (the document may hold one) is autosaved as "untitled".
        /// </summary>
        public static string AutosavePath(string userDir, string id) =>
            Path.Combine(userDir, "autosave", FileNameFor(MapValidator.IsValidId(id) && !IsReservedName(id) ? id : "untitled"));

        public const double AutosaveSeconds = 60.0;

        /// <summary>True when unsaved changes have waited <see cref="AutosaveSeconds"/> since <paramref name="last"/>.</summary>
        public static bool AutosaveDue(double now, double last, bool dirty) => dirty && now - last >= AutosaveSeconds;

        /// <summary>Same file (full paths, ignoring case as Windows does). Nulls never match.</summary>
        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>
        /// Checks that <paramref name="id"/> may be saved. The document may overwrite only its own file
        /// (<paramref name="originPath"/>: the file it was loaded from or last saved to; null for a new map).
        /// </summary>
        /// <param name="repositoryPathOf">File of the repository map with this id, or null when there is none.</param>
        /// <param name="fileExists">Whether a file exists (the target may hold a file the scan rejected).</param>
        /// <returns>Null when the save may go ahead (<paramref name="targetPath"/> is set), else the reason.</returns>
        public static string CheckSaveTarget(string id, string userDir, string originPath,
            Func<string, string> repositoryPathOf, Func<string, bool> fileExists, out string targetPath)
        {
            targetPath = null;
            if (!MapValidator.IsValidId(id))
                return $"'{id}' is not a valid map id (3 to 64 characters: lowercase letters, digits, '.', '-', '_')";
            if (IsReservedName(id))
                return $"'{id}' is a reserved file name on Windows; choose another id";
            if (string.IsNullOrEmpty(userDir)) return "the user maps folder is unknown";

            string target = TargetPath(userDir, id);
            string owner = repositoryPathOf?.Invoke(id);
            if (owner != null && !SamePath(owner, originPath))
                return $"the id '{id}' is already used by another map ({owner}); change the id or use Save As";
            if (owner != null && !SamePath(owner, target))
                return $"the map '{id}' lives outside the user maps folder ({owner}); a copy with the same id would hide it, use Save As";
            if (owner == null && fileExists != null && fileExists(target) && !SamePath(target, originPath))
                return $"a file named {FileNameFor(id)} already exists in the maps folder; change the id or use Save As";
            targetPath = target;
            return null;
        }

        /// <summary>
        /// The other map's file that saving <paramref name="id"/> would replace once the user confirms. Null when
        /// there is nothing to replace, or the clash is with a map outside the user folder.
        /// </summary>
        public static string OverwriteTarget(string id, string userDir, string originPath,
            Func<string, string> repositoryPathOf, Func<string, bool> fileExists)
        {
            if (!MapValidator.IsValidId(id) || IsReservedName(id) || string.IsNullOrEmpty(userDir)) return null;
            string target = TargetPath(userDir, id);
            string owner = repositoryPathOf?.Invoke(id);
            if (SamePath(target, originPath) || (owner != null && !SamePath(owner, target))) return null;
            return fileExists(target) ? target : null;
        }

        /// <summary>
        /// Where a deleted map goes: <c>deleted/&lt;id&gt;.ssmap.json</c>, then <c>-2</c>, <c>-3</c>. The scan never
        /// reads that folder. An id that cannot name a file becomes "untitled".
        /// </summary>
        public static string DeletedPath(string userDir, string id, Func<string, bool> exists)
        {
            if (!MapValidator.IsValidId(id) || IsReservedName(id)) id = "untitled";
            string dir = Path.Combine(userDir, "deleted");
            string path = Path.Combine(dir, FileNameFor(id));
            for (int n = 2; exists(path); n++) path = Path.Combine(dir, FileNameFor(id + "-" + n));
            return path;
        }

        /// <summary>
        /// True only for a map file directly in the user folder or its autosave folder: never a package map, and
        /// never anything reached through <c>..</c>.
        /// </summary>
        public static bool CanDelete(string file, string userDir)
        {
            if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(userDir)) return false;
            try
            {
                string full = Path.GetFullPath(file);
                string name = Path.GetFileName(full);
                if (name.Length <= Extension.Length || !name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return false;
                string dir = Path.GetDirectoryName(full);
                string root = Path.GetFullPath(userDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return SamePath(dir, root) || SamePath(dir, Path.Combine(root, "autosave"));
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Moves the map file (and its author ghosts, or an autosave's <c>.origin</c>) out of the way; nothing is
        /// overwritten and no other file is touched. Returns where the map went.
        /// </summary>
        public static string Delete(string file, string userDir, string id)
        {
            if (!CanDelete(file, userDir)) throw new InvalidOperationException($"'{file}' is not one of your own maps.");
            string target = DeletedPath(userDir, id, p => File.Exists(p) || Directory.Exists(p) || AuthorGhosts(p).Any());
            var ghosts = AuthorGhosts(file);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Move(file, target);
            foreach (var ghost in ghosts) // "-<hash>.author.ghost" follows the new name
                File.Move(ghost, Stem(target) + ghost.Substring(ghost.Length - GhostTail));
            File.Delete(file + Autosaves.OriginSuffix);
            return target;
        }

        /// <summary>Deletes the author ghosts of every layout next to <paramref name="mapFile"/>.</summary>
        public static void DeleteAuthorGhosts(string mapFile)
        {
            foreach (var ghost in AuthorGhosts(mapFile)) File.Delete(ghost);
        }

        private const string GhostSuffix = ".author.ghost";
        private static readonly int GhostTail = "-01234567".Length + GhostSuffix.Length;

        private static string Stem(string mapFile) => mapFile.Substring(0, mapFile.Length - Extension.Length);

        // Exactly "<stem>-<8 hex>.author.ghost": a longer stem's ghosts belong to another map.
        private static string[] AuthorGhosts(string mapFile)
        {
            string stem = Path.GetFileName(Stem(mapFile));
            string dir = Path.GetDirectoryName(Path.GetFullPath(mapFile));
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            var pattern = new Regex(@"\A" + Regex.Escape(stem) + @"-[0-9a-f]{8}\.author\.ghost\z", RegexOptions.IgnoreCase);
            return Directory.GetFiles(dir).Where(f => pattern.IsMatch(Path.GetFileName(f))).ToArray();
        }

        /// <summary><c>&lt;id&gt;-copy</c>, then <c>-copy-2</c>, ..., at most 64 characters.</summary>
        public static string DuplicateId(string id, Func<string, bool> taken)
        {
            if (!MapValidator.IsValidId(id) || IsReservedName(id)) id = "map";
            for (int n = 1; n <= 1000; n++)
            {
                string suffix = n == 1 ? "-copy" : "-copy-" + n;
                string candidate = (id.Length + suffix.Length <= 64 ? id : id.Substring(0, 64 - suffix.Length)) + suffix;
                if (!taken(candidate)) return candidate;
            }
            throw new InvalidOperationException("no free id for the copy");
        }

        /// <summary>
        /// Writes a copy of <paramref name="doc"/>, named "... copy", into the user folder with the author ghost that
        /// lies next to <paramref name="mapFile"/>. Never overwrites. Returns the new map file.
        /// </summary>
        /// <param name="idUsed">Whether another listed map has this id.</param>
        public static string Duplicate(MapDocument doc, string mapFile, string userDir, Func<string, bool> idUsed)
        {
            var copy = Snapshot(doc);
            copy.Id = DuplicateId(doc.Id, id => idUsed(id) || File.Exists(TargetPath(userDir, id)) ||
                                                 File.Exists(RecordPaths.Author(TargetPath(userDir, id), doc)));
            copy.Name = doc.Name + " copy";
            var errors = SaveBlockingErrors(MapValidator.Validate(copy), false);
            if (errors.Count > 0) throw new InvalidOperationException(errors[0].Path + ": " + errors[0].Message);

            string target = TargetPath(userDir, copy.Id);
            string json = MapSerializer.Save(copy);
            Directory.CreateDirectory(userDir);
            CopyAuthorGhost(mapFile, target, doc);
            WriteAtomic(target, json);
            return target;
        }

        /// <summary>
        /// Gives the map in <paramref name="file"/> a new display name. Its id and file stay, so records and the
        /// author ghost stay with it.
        /// </summary>
        public static void Rename(MapDocument doc, string file, string name, string userDir)
        {
            if (!CanDelete(file, userDir)) throw new InvalidOperationException($"'{file}' is not one of your own maps.");
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("the name is empty");
            var renamed = Snapshot(doc);
            renamed.Name = name;
            var errors = SaveBlockingErrors(MapValidator.Validate(renamed), false);
            if (errors.Count > 0) throw new InvalidOperationException(errors[0].Path + ": " + errors[0].Message);
            // Found before the write: afterwards every autosave of this map would look older than it.
            var autosaves = Autosaves.List(userDir).Where(a => SamePath(a.OriginPath, file)).ToList();
            WriteAtomic(file, MapSerializer.Save(renamed));
            foreach (var a in autosaves) // rewritten, so newer than the map and still able to save over it
            {
                if (a.Doc.Name == doc.Name) a.Doc.Name = name;
                WriteAtomic(a.FilePath, MapSerializer.Save(a.Doc));
            }
        }

        /// <summary>
        /// Copies the author ghost of <paramref name="doc"/>'s layout from next to <paramref name="fromMapFile"/> to
        /// <paramref name="toMapFile"/>'s name. Nothing to do when there is none or both are the same file.
        /// </summary>
        public static void CopyAuthorGhost(string fromMapFile, string toMapFile, MapDocument doc)
        {
            if (string.IsNullOrEmpty(fromMapFile) || SamePath(fromMapFile, toMapFile)) return;
            string ghost = RecordPaths.Author(fromMapFile, doc);
            if (File.Exists(ghost)) File.Copy(ghost, RecordPaths.Author(toMapFile, doc), true);
        }

        /// <summary>True when the map has no finish marker: it can be saved and edited, but not played.</summary>
        public static bool IsUnfinished(MapDocument doc) => doc?.Markers?.Finish == null;

        /// <summary>
        /// The errors that stop a save: all of them except a missing finish, and with <paramref name="saveAs"/>
        /// except the id (Save As picks a new one).
        /// </summary>
        public static List<ValidationIssue> SaveBlockingErrors(ValidationResult v, bool saveAs) =>
            v.Issues.Where(i => i.IsError && i.Path != "markers.finish" && !(saveAs && i.Path == "id")).ToList();

        /// <summary>
        /// The id Save As uses: the document's own id when it is free (no repository map, no file, and not the
        /// document's own file), else a fresh id from the name (<see cref="MapIds.FromName"/>) that is free.
        /// </summary>
        public static string SaveAsId(MapDocument doc, string userDir, string originPath,
            IEnumerable<string> existingIds, Func<string, bool> fileExists)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            var taken = new HashSet<string>(existingIds?.Where(x => x != null) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            bool Free(string id) => MapValidator.IsValidId(id) && !IsReservedName(id) && !taken.Contains(id) &&
                                    !(fileExists?.Invoke(TargetPath(userDir, id)) ?? false) &&
                                    !SamePath(TargetPath(userDir, id), originPath);
            if (Free(doc.Id)) return doc.Id;
            if (!string.IsNullOrEmpty(doc.Id)) taken.Add(doc.Id);
            for (int guard = 0; guard < 1000; guard++)
            {
                string candidate = MapIds.FromName(doc.Name, taken);
                if (Free(candidate)) return candidate;
                taken.Add(candidate);
            }
            throw new InvalidOperationException("no free map id found");
        }

        /// <summary>True when a file with this text would be refused by the scanner and by online sync.</summary>
        public static bool TooLarge(string text) => Encoding.UTF8.GetByteCount(text) > MapFileScanner.MaxFileBytes;

        /// <summary>
        /// Writes <paramref name="text"/> to <paramref name="path"/> through a temporary file in the same folder,
        /// then replaces the target, so a failed write never leaves a half-written map. UTF-8 without BOM.
        /// </summary>
        public static void WriteAtomic(string path, string text)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is empty", nameof(path));
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllText(tmp, text ?? "", new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch (PlatformNotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
                }
                else File.Move(tmp, path);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            }
        }

        /// <summary>
        /// A fresh document parsed from the serialized bytes of <paramref name="doc"/>: what a save would contain,
        /// and a new object each time (the InitLevel hook compares documents by reference).
        /// </summary>
        public static MapDocument Snapshot(MapDocument doc)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            return MapSerializer.Load(MapSerializer.Save(doc));
        }

        /// <summary>A new, unsaved map on <paramref name="host"/>: no pieces and no start or finish yet.</summary>
        public static MapDocument NewEmpty(string host, string gameBuild) => new MapDocument
        {
            Id = "untitled",
            Name = "Untitled",
            Author = "",
            Version = "1.0.0",
            Difficulty = 1,
            Host = host,
            GameBuild = gameBuild,
            Markers = new Markers(),
        };

        /// <summary>
        /// Where the editor's cursor and camera go when <paramref name="doc"/> is loaded: its start marker, else its
        /// first piece; null when it has neither (the cursor stays). A copy (x, y, z).
        /// </summary>
        public static float[] FocusPoint(MapDocument doc)
        {
            var start = doc?.Markers?.Start?.Pos;
            if (start != null && start.Length >= 3) return new[] { start[0], start[1], start[2] };
            var pieces = doc?.Pieces;
            if (pieces != null)
                foreach (var p in pieces)
                    if (p?.Pos != null && p.Pos.Length >= 3) return new[] { p.Pos[0], p.Pos[1], p.Pos[2] };
            return null;
        }

        /// <summary>A deep copy of <paramref name="doc"/> with only the host level replaced.</summary>
        public static MapDocument WithHost(MapDocument doc, string host)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("host is blank", nameof(host));
            var copy = Snapshot(doc);
            copy.Host = host;
            return copy;
        }
    }

    /// <summary>
    /// "Press again to confirm" for actions that would lose unsaved changes, without a blocking dialog: the first
    /// request for a key arms it and returns false; a second request for the same key within the window returns
    /// true. A request for another key re-arms for that key.
    /// </summary>
    public sealed class ConfirmGate
    {
        public const double DefaultWindow = 4.0;

        private readonly Func<double> _clock;
        private readonly double _window;
        private readonly double _minDelay;
        private string _armedKey;
        private double _armedAt;

        public ConfirmGate(Func<double> clock, double window = DefaultWindow, double minDelay = 0)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _window = window;
            _minDelay = minDelay;
        }

        /// <summary>True on the confirming (second) request; false when this request only armed the gate.</summary>
        public bool Confirm(string key)
        {
            double now = _clock();
            if (_armedKey != null && string.Equals(_armedKey, key, StringComparison.Ordinal) && now - _armedAt <= _window)
            {
                if (now - _armedAt < _minDelay) return false; // a double click is not a confirmation
                _armedKey = null;
                return true;
            }
            _armedKey = key;
            _armedAt = now;
            return false;
        }

        public void Reset() => _armedKey = null;
    }
}
