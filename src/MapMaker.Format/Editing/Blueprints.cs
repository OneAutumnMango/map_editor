using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Format.Catalog;

namespace MapMaker.Format.Editing
{
    /// <summary>
    /// Saved groups of pieces, one file each. A blueprint is a <see cref="MapDocument"/> holding only the pieces
    /// (positions relative to its origin) and the surface presets they use.
    /// </summary>
    public static class Blueprints
    {
        public const string Extension = ".blueprint.json";
        public const string IdPrefix = "blueprint:";
        public const int MaxNameLength = 40;

        public static bool IsId(string id) => id != null && id.StartsWith(IdPrefix, StringComparison.Ordinal);
        public static string Id(string name) => IdPrefix + name;
        public static string NameOf(string id) => IsId(id) ? id.Substring(IdPrefix.Length) : id;

        /// <summary>
        /// The listed pieces as a blueprint. The origin is <paramref name="centre"/> moved to a whole number of metres
        /// from the first piece's pivot, so pieces that sat on the grid stay on it when placed. Null with no pieces.
        /// </summary>
        public static MapDocument Create(MapDocument d, IEnumerable<int> indexes, Vec3 centre)
        {
            var pieces = indexes.Distinct().Where(i => i >= 0 && i < d.Pieces.Count).OrderBy(i => i)
                .Select(i => Copies.Of(d.Pieces[i])).ToList();
            if (pieces.Count == 0) return null;
            var first = pieces[0].Pos;
            var origin = new[]
            {
                first[0] + (float)Math.Round(centre.X - first[0]),
                first[1] + (float)Math.Round(centre.Y - first[1]),
                first[2] + (float)Math.Round(centre.Z - first[2]),
            };
            foreach (var p in pieces)
                for (int k = 0; k < 3; k++) p.Pos[k] -= origin[k];
            var used = (d.Surfaces ?? new List<SurfacePreset>())
                .Where(s => pieces.Any(p => string.Equals(p.Surface, s.Name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.EdgeSurface, s.Name, StringComparison.OrdinalIgnoreCase)));
            return new MapDocument { Pieces = pieces, Surfaces = used.Select(s => s.Clone()).ToList() };
        }

        /// <summary>
        /// Appends the blueprint's pieces with its origin at <paramref name="pos"/>, turned by <paramref name="rot"/>,
        /// as one command. Presets the map lacks come with it; a surface that still can't be had becomes the default
        /// and is listed in <paramref name="missing"/>. Null when the pieces would not fit.
        /// </summary>
        public static IEditCommand Place(MapDocument d, MapDocument blueprint, Vec3 pos, Quat rot,
            Func<string, bool> isGameSurface, out IReadOnlyList<string> missing)
        {
            var unknown = new List<string>();
            missing = unknown;
            if (blueprint.Pieces.Count == 0 || d.Pieces.Count + blueprint.Pieces.Count > MapSerializer.MaxPieces) return null;
            var mine = d.Surfaces ?? new List<SurfacePreset>();
            var surfaces = mine.ToList();
            var copies = blueprint.Pieces.Select(Copies.Of).ToList();
            foreach (var p in copies)
            {
                var at = pos + rot * new Vec3(p.Pos[0], p.Pos[1], p.Pos[2]);
                var turned = rot * new Quat(p.Rot[0], p.Rot[1], p.Rot[2], p.Rot[3]);
                p.Pos = new[] { at.X, at.Y, at.Z };
                p.Rot = new[] { turned.X, turned.Y, turned.Z, turned.W };
                p.Surface = Had(p.Surface);
                p.EdgeSurface = Had(p.EdgeSurface);
                p.Text = AssetIds.CleanText(p.Text);
            }

            // The name the map knows the surface by, taking the blueprint's preset along when it must.
            string Had(string name)
            {
                if (string.IsNullOrEmpty(name)) return name;
                bool Named(SurfacePreset s) => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase);
                var have = surfaces.FirstOrDefault(Named);
                if (have != null) return have.Name;
                if (isGameSurface(name)) return name;
                var wanted = blueprint.Surfaces?.FirstOrDefault(Named);
                if (wanted != null && surfaces.Count < SurfacePreset.MaxPerMap)
                {
                    surfaces.Add(have = wanted.Clone());
                    return have.Name;
                }
                if (!unknown.Contains(name, StringComparer.OrdinalIgnoreCase)) unknown.Add(name);
                return null;
            }
            var paste = new Paste(copies, new Vec3(0, 0, 0));
            return surfaces.Count == mine.Count ? (IEditCommand)paste
                : new Batch(new IEditCommand[] { new SetSurfacePresets(mine, surfaces), paste });
        }

        /// <summary>The saved blueprints' names, sorted.</summary>
        public static List<string> List(string dir) =>
            Directory.Exists(dir)
                ? Directory.GetFiles(dir, "*" + Extension).Select(f => Path.GetFileName(f))
                    .Select(f => f.Substring(0, f.Length - Extension.Length))
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

        /// <summary>Saves under <paramref name="name"/>, or with a number if it is taken. Returns the name used.</summary>
        public static string Save(string dir, string name, MapDocument blueprint)
        {
            var invalid = Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|").ToArray();
            string clean = new string((name ?? "").Where(c => !invalid.Contains(c)).ToArray()).Trim().Trim('.');
            if (clean.Length > MaxNameLength) clean = clean.Substring(0, MaxNameLength).Trim();
            if (clean.Length == 0) clean = "Blueprint";
            Directory.CreateDirectory(dir);
            string free = clean;
            for (int n = 2; File.Exists(FileOf(dir, free)); n++) free = clean + " " + n;
            MapFileRules.WriteAtomic(FileOf(dir, free), MapSerializer.Save(blueprint));
            return free;
        }

        public static MapDocument Load(string dir, string name) => MapSerializer.Load(File.ReadAllText(FileOf(dir, name)));

        /// <summary>Renames the file to <c>*.deleted</c>, so it leaves the list but can be got back.</summary>
        public static void Delete(string dir, string name)
        {
            var file = FileOf(dir, name);
            var to = file + ".deleted";
            for (int n = 2; File.Exists(to); n++) to = file + "." + n + ".deleted";
            File.Move(file, to);
        }

        private static string FileOf(string dir, string name) => Path.Combine(dir, name + Extension);
    }
}
