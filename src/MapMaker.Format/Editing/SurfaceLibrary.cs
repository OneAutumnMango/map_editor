using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace MapMaker.Format.Editing
{
    /// <summary>
    /// The player's own surfaces, shared by every map, in one JSON file. A map never refers to it: using one copies
    /// it into the map, so maps stay self-contained.
    /// </summary>
    public static class SurfaceLibrary
    {
        public const string FileName = "surfaces.json";

        /// <summary>The usable surfaces in the file, in order; empty when there is no file.</summary>
        public static List<SurfacePreset> Load(string path) =>
            File.Exists(path)
                ? Unique(JsonConvert.DeserializeObject<List<SurfacePreset>>(File.ReadAllText(path)) ?? new List<SurfacePreset>())
                : new List<SurfacePreset>();

        public static void Write(string path, IEnumerable<SurfacePreset> surfaces)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(surfaces.ToList(), Formatting.Indented));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        /// <summary>The list with <paramref name="p"/> in place of the surface of the same name, or at the end.</summary>
        public static List<SurfacePreset> Put(IEnumerable<SurfacePreset> surfaces, SurfacePreset p)
        {
            var list = surfaces.ToList();
            int at = list.FindIndex(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (at < 0) list.Add(p.Clone());
            else list[at] = p.Clone();
            return list;
        }

        /// <summary>Every surface of the maps; of two with one name, the first.</summary>
        public static List<SurfacePreset> FromMaps(IEnumerable<MapDocument> maps) =>
            Unique(maps.SelectMany(m => m.Surfaces ?? new List<SurfacePreset>()));

        private static List<SurfacePreset> Unique(IEnumerable<SurfacePreset> surfaces)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return surfaces.Where(p => p != null && PresetEdits.CanSave(p) && names.Add(p.Name)).ToList();
        }
    }
}
