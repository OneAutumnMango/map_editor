using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MapEditor.Format.Editing
{
    /// <summary>
    /// The autosave files (<see cref="MapFileRules.AutosavePath"/>). Only that folder is ever written, never a map
    /// file, and a leftover is only replaced by the session that wrote or opened it. Beside each autosave,
    /// <c>.origin</c> holds the map file it came from.
    /// </summary>
    public static class Autosaves
    {
        internal const string OriginSuffix = ".origin";

        /// <summary>Writes <paramref name="doc"/>; throws when it could not, leaving earlier autosaves in place.</summary>
        /// <param name="originPath">The map file the document may be saved over; null for none.</param>
        /// <param name="owned">The autosave this session last wrote or was opened from; null for none.</param>
        /// <returns>The file written: the session's <paramref name="owned"/> from now on.</returns>
        public static string Write(string userDir, MapDocument doc, string originPath, string owned)
        {
            string json = MapSerializer.Save(doc);
            MapSerializer.Load(json); // what is written must load back
            string path = MapFileRules.AutosavePath(userDir, doc.Id);
            if (File.Exists(path) && !MapFileRules.SamePath(path, owned)) SetAside(path);
            // The origin first: a map without one is only ever refused on save, never written over another file.
            if (string.IsNullOrEmpty(originPath)) File.Delete(Ensure(path) + OriginSuffix);
            else MapFileRules.WriteAtomic(path + OriginSuffix, Path.GetFullPath(originPath));
            MapFileRules.WriteAtomic(path, json);
            if (owned != null && !MapFileRules.SamePath(owned, path)) Delete(owned);
            return path;
        }

        public static void Delete(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            File.Delete(path);
            File.Delete(path + OriginSuffix);
        }

        /// <summary>The leftovers, newest first. Unreadable files are reported in <paramref name="errors"/>.</summary>
        public static List<MapEntry> List(string userDir, List<string> errors = null)
        {
            var found = new List<MapEntry>();
            string dir = Path.GetDirectoryName(MapFileRules.AutosavePath(userDir, null));
            if (!Directory.Exists(dir)) return found;
            foreach (var path in Directory.GetFiles(dir)
                         .Where(f => f.EndsWith(MapFileRules.Extension, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    if (new FileInfo(path).Length > MapFileScanner.MaxFileBytes) throw new IOException("file is too large");
                    var doc = MapSerializer.Load(File.ReadAllText(path, Encoding.UTF8));
                    found.Add(new MapEntry
                    {
                        FilePath = path, Doc = doc, FromUserFolder = true, IsAutosave = true,
                        Unfinished = MapFileRules.IsUnfinished(doc), OriginPath = OriginOf(path),
                    });
                }
                catch (Exception e) { errors?.Add(path + ": " + e.Message); }
            }
            return found;
        }

        // A map file written after the autosave holds work the autosave does not: it is not offered for overwriting.
        private static string OriginOf(string path)
        {
            if (!File.Exists(path + OriginSuffix)) return null;
            string origin = File.ReadAllText(path + OriginSuffix, Encoding.UTF8).Trim();
            if (!File.Exists(origin)) return null;
            return File.GetLastWriteTimeUtc(origin) <= File.GetLastWriteTimeUtc(path) ? origin : null;
        }

        // '~' is not allowed in map ids, so these names never collide with a map's own slot.
        private static void SetAside(string path)
        {
            string stem = path.Substring(0, path.Length - MapFileRules.Extension.Length);
            int n = 2;
            string aside;
            while (File.Exists(aside = stem + "~" + n + MapFileRules.Extension)) n++;
            File.Delete(aside + OriginSuffix);
            if (File.Exists(path + OriginSuffix)) File.Move(path + OriginSuffix, aside + OriginSuffix);
            File.Move(path, aside);
        }

        private static string Ensure(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            return path;
        }
    }
}
