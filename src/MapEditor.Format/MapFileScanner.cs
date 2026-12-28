using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MapEditor.Format.Editing;

namespace MapEditor.Format
{
    public class MapEntry
    {
        public string FilePath { get; set; }
        public MapDocument Doc { get; set; }
        public bool FromUserFolder { get; set; }
        /// <summary>No finish marker yet: listed for editing, not playable.</summary>
        public bool Unfinished { get; set; }
        /// <summary>An autosave leftover: <see cref="FilePath"/> is the autosave, not the map's file.</summary>
        public bool IsAutosave { get; set; }
        /// <summary>For an autosave: the map file it may be saved over; null when there is none.</summary>
        public string OriginPath { get; set; }
    }

    /// <summary>Map file paths found by <see cref="MapFileScanner.EnumerateMapFiles"/>, each list sorted ordinally.</summary>
    public class MapFileList
    {
        public List<string> UserFiles { get; } = new List<string>();
        public List<string> PluginFiles { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    public class ScanResult
    {
        public List<MapEntry> Maps { get; } = new List<MapEntry>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// Finds map files in the user folder (top level only) and in Thunderstore package folders
    /// (any <c>maps</c> directory under the plugins folder). Never throws; problems are reported in the result.
    /// </summary>
    public static class MapFileScanner
    {
        public const string Extension = ".ssmap.json";
        public const long MaxFileBytes = 5L * 1024 * 1024;
        private const string MapsFolderName = "maps";

        /// <summary>A scan error with the map file's folder dropped, short enough to show on screen.</summary>
        public static string ShortError(string error)
        {
            int at = error.IndexOf(Extension + ": ", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return error;
            int name = error.LastIndexOfAny(new[] { '\\', '/' }, at) + 1;
            return error.Substring(name);
        }

        public static ScanResult Scan(string userDir, string pluginsDir, Func<string, bool> hostExists)
        {
            var result = new ScanResult();
            try
            {
                var userFiles = new List<string>();
                if (!string.IsNullOrEmpty(userDir) && Directory.Exists(userDir))
                    CollectMapFiles(userDir, userFiles, result);

                var pluginFiles = new List<string>();
                if (!string.IsNullOrEmpty(pluginsDir) && Directory.Exists(pluginsDir))
                    Walk(pluginsDir, pluginFiles, result);

                var byId = new Dictionary<string, MapEntry>(StringComparer.Ordinal);
                Load(userFiles, true, hostExists, byId, result);
                Load(pluginFiles, false, hostExists, byId, result);

                result.Maps.AddRange(byId.Values.OrderBy(m => m.Doc.Id, StringComparer.Ordinal));
            }
            catch (Exception ex)
            {
                // Last-resort guard: scanning must never take the caller down.
                result.Errors.Add("Map scan failed: " + ex.Message);
            }
            return result;
        }

        /// <summary>
        /// The map files <see cref="Scan"/> would read, without parsing them: the top level of the user folder
        /// (so subfolders such as <c>received/</c> are never included), then every <c>maps</c> folder under the
        /// plugins folder. Never throws.
        /// </summary>
        public static MapFileList EnumerateMapFiles(string userDir, string pluginsDir)
        {
            var list = new MapFileList();
            var result = new ScanResult();
            try
            {
                if (!string.IsNullOrEmpty(userDir) && Directory.Exists(userDir))
                    CollectMapFiles(userDir, list.UserFiles, result);
                if (!string.IsNullOrEmpty(pluginsDir) && Directory.Exists(pluginsDir))
                    Walk(pluginsDir, list.PluginFiles, result);
            }
            catch (Exception ex)
            {
                result.Errors.Add("Map file listing failed: " + ex.Message);
            }
            list.UserFiles.Sort(StringComparer.Ordinal);
            list.PluginFiles.Sort(StringComparer.Ordinal);
            list.Errors.AddRange(result.Errors);
            return list;
        }

        private static bool IsMapFile(string path) =>
            path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Adds the map files directly inside <paramref name="dir"/>.</summary>
        private static void CollectMapFiles(string dir, List<string> into, ScanResult result)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                    if (IsMapFile(f)) into.Add(f);
            }
            catch (Exception ex) when (IsIoError(ex))
            {
                result.Errors.Add(dir + ": cannot list files: " + ex.Message);
            }
        }

        /// <summary>Manual recursion so one inaccessible folder does not abort the walk; reparse points are not followed.</summary>
        private static void Walk(string dir, List<string> into, ScanResult result)
        {
            if (string.Equals(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    MapsFolderName, StringComparison.OrdinalIgnoreCase))
                CollectMapFiles(dir, into, result);

            string[] subs;
            try
            {
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (IsIoError(ex))
            {
                result.Errors.Add(dir + ": cannot list folders: " + ex.Message);
                return;
            }

            foreach (var sub in subs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception ex) when (IsIoError(ex))
                {
                    result.Errors.Add(sub + ": cannot inspect folder: " + ex.Message);
                    continue;
                }
                Walk(sub, into, result);
            }
        }

        private static void Load(List<string> files, bool fromUser, Func<string, bool> hostExists,
            Dictionary<string, MapEntry> byId, ScanResult result)
        {
            files.Sort(StringComparer.Ordinal);
            foreach (var path in files)
            {
                try
                {
                    long len = new FileInfo(path).Length;
                    if (len > MaxFileBytes)
                    {
                        result.Errors.Add(path + ": file is too large (" + len + " bytes, limit " + MaxFileBytes + ").");
                        continue;
                    }

                    var doc = MapSerializer.Load(File.ReadAllText(path, Encoding.UTF8));
                    var validation = MapValidator.Validate(doc, hostExists);

                    // A missing finish alone does not reject a map: it is listed as unfinished.
                    if (!validation.IsValid && MapFileRules.SaveBlockingErrors(validation, false).Count > 0)
                    {
                        var sb = new StringBuilder(path).Append(": invalid map");
                        foreach (var i in validation.Issues.Where(i => i.IsError))
                            sb.Append("; ").Append(i.Path).Append(": ").Append(i.Message);
                        result.Errors.Add(sb.ToString());
                        continue;
                    }

                    if (byId.TryGetValue(doc.Id, out var winner))
                    {
                        result.Warnings.Add("Duplicate map id '" + doc.Id + "': using " + winner.FilePath + ", ignoring " + path + ".");
                        continue;
                    }

                    foreach (var i in validation.Issues)
                        result.Warnings.Add(path + ": " + i.Path + ": " + i.Message);
                    byId[doc.Id] = new MapEntry
                    {
                        FilePath = path, Doc = doc, FromUserFolder = fromUser,
                        Unfinished = MapFileRules.IsUnfinished(doc),
                    };
                }
                catch (MapFormatException ex)
                {
                    result.Errors.Add(path + ": " + (string.IsNullOrEmpty(ex.JsonPath) ? "" : ex.JsonPath + ": ") + ex.Message);
                }
                catch (Exception ex)
                {
                    result.Errors.Add(path + ": " + ex.Message);
                }
            }
        }

        private static bool IsIoError(Exception ex) =>
            ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException
            || ex is ArgumentException || ex is NotSupportedException;
    }
}
