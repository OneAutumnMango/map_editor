using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MapEditor.Format.Editing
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
        private string _armedKey;
        private double _armedAt;

        public ConfirmGate(Func<double> clock, double window = DefaultWindow)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _window = window;
        }

        /// <summary>True on the confirming (second) request; false when this request only armed the gate.</summary>
        public bool Confirm(string key)
        {
            double now = _clock();
            if (_armedKey != null && string.Equals(_armedKey, key, StringComparison.Ordinal) && now - _armedAt <= _window)
            {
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
