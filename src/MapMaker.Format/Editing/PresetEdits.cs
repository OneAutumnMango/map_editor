using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace MapMaker.Format.Editing
{
    /// <summary>
    /// Commands for the map's surface presets. Each returns null when nothing would change, or when the result
    /// could not be saved as a valid map. Names are compared ignoring case.
    /// </summary>
    public static class PresetEdits
    {
        public static IEditCommand Add(MapDocument d, SurfacePreset p)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (p == null) throw new ArgumentNullException(nameof(p));
            var list = List(d);
            if (list.Count >= SurfacePreset.MaxPerMap || d.FindSurface(p.Name) != null || !CanSave(p)) return null;
            return new SetSurfacePresets(list, list.Concat(new[] { p }).ToList());
        }

        /// <summary>Replaces the values of the preset <paramref name="name"/>; the name itself stays (see <see cref="Rename"/>).</summary>
        public static IEditCommand Change(MapDocument d, string name, SurfacePreset after)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (after == null) throw new ArgumentNullException(nameof(after));
            var old = d.FindSurface(name);
            if (old == null || after.Name != old.Name || !CanSave(after) ||
                JsonConvert.SerializeObject(old) == JsonConvert.SerializeObject(after)) return null;
            return Replace(d, old, after);
        }

        /// <summary>Renames a preset and moves its pieces to the new name.</summary>
        public static IEditCommand Rename(MapDocument d, string name, string newName)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            var old = d.FindSurface(name);
            if (old == null || old.Name == newName) return null;
            var taken = d.FindSurface(newName);
            if (taken != null && taken != old) return null;
            var renamed = old.Clone();
            renamed.Name = newName;
            return CanSave(renamed) ? WithPieces(d, Replace(d, old, renamed), old.Name, newName) : null;
        }

        /// <summary>Puts <paramref name="draft"/>, renamed or not, in place of the preset <paramref name="name"/>.</summary>
        public static IEditCommand Save(MapDocument d, string name, SurfacePreset draft)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            var old = d.FindSurface(name);
            if (old == null || !CanSave(draft) || JsonConvert.SerializeObject(old) == JsonConvert.SerializeObject(draft)) return null;
            var taken = d.FindSurface(draft.Name);
            if (taken != null && taken != old) return null;
            var replace = Replace(d, old, draft.Clone());
            return old.Name == draft.Name ? replace : WithPieces(d, replace, old.Name, draft.Name);
        }

        /// <summary>Removes a preset; its pieces go back to its base surface.</summary>
        public static IEditCommand Delete(MapDocument d, string name)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            var old = d.FindSurface(name);
            if (old == null) return null;
            var list = List(d);
            return WithPieces(d, new SetSurfacePresets(list, list.Where(s => s != old).ToList()), old.Name, old.Base);
        }

        /// <summary>
        /// Puts the preset <paramref name="name"/> on the listed pieces. One the map lacks is first copied into it from
        /// <paramref name="library"/>, or is a built-in.
        /// </summary>
        public static IEditCommand Assign(MapDocument d, IEnumerable<int> pieces, string name, bool edges = false,
            IEnumerable<SurfacePreset> library = null)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            var indexes = (pieces ?? throw new ArgumentNullException(nameof(pieces)))
                .Where(i => i >= 0 && i < d.Pieces.Count).ToList();
            if (indexes.Count == 0) return null;

            var preset = d.FindSurface(name);
            if (preset != null) return GroupEdits.SetSurfaces(d, indexes, preset.Name, edges);

            var added = library?.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Clone();
            if (added == null) added = SurfacePreset.BuiltIn(name);
            if (added == null) return null;
            var add = Add(d, added);
            if (add == null) return null;
            var set = GroupEdits.SetSurfaces(d, indexes, added.Name, edges);
            return set == null ? add : new Batch(new[] { add, set });
        }

        /// <summary>
        /// Appends copies of <paramref name="pieces"/>, moved by <paramref name="offset"/>, with only surfaces the map
        /// can have: a held or copied piece may name a preset that was renamed, deleted or undone since. A built-in
        /// is added to the map first when it is named and missing; any other unknown name becomes no surface and
        /// is listed in <paramref name="missing"/>.
        /// </summary>
        public static IEditCommand Paste(MapDocument d, IEnumerable<PieceRef> pieces, Vec3 offset, Func<string, bool> isGameSurface,
            out IReadOnlyList<string> missing)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (isGameSurface == null) throw new ArgumentNullException(nameof(isGameSurface));
            var copies = (pieces ?? throw new ArgumentNullException(nameof(pieces))).Select(Copies.Of).ToList();
            var unknown = new List<string>();
            missing = unknown;
            // Too many pieces: Paste does nothing, so no preset may be added either.
            if (d.Pieces.Count + copies.Count > MapSerializer.MaxPieces) return new Paste(copies, offset);

            var added = new List<SurfacePreset>();
            string Known(string name)
            {
                if (string.IsNullOrEmpty(name)) return name;
                var preset = d.FindSurface(name);
                if (preset != null) return preset.Name;
                if (isGameSurface(name)) return name;
                var builtIn = added.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (builtIn != null) return builtIn.Name;
                builtIn = SurfacePreset.BuiltIn(name);
                if (builtIn != null && (d.Surfaces?.Count ?? 0) + added.Count < SurfacePreset.MaxPerMap)
                {
                    added.Add(builtIn);
                    return builtIn.Name;
                }
                if (!unknown.Contains(name, StringComparer.OrdinalIgnoreCase)) unknown.Add(name);
                return null;
            }
            foreach (var p in copies)
            {
                p.Surface = Known(p.Surface);
                p.EdgeSurface = Known(p.EdgeSurface);
            }
            var paste = new Paste(copies, offset);
            if (added.Count == 0) return paste;
            var list = List(d);
            return new Batch(new IEditCommand[] { new SetSurfacePresets(list, list.Concat(added).ToList()), paste });
        }

        /// <summary><paramref name="wanted"/>, or it with the first free number from 2, cut to fit the name limit.</summary>
        public static string FreeName(MapDocument d, string wanted)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (wanted == null) throw new ArgumentNullException(nameof(wanted));
            string name = Cut(wanted, SurfacePreset.MaxNameLength);
            for (int n = 2; d.FindSurface(name) != null; n++)
            {
                string suffix = " " + n;
                name = Cut(wanted, SurfacePreset.MaxNameLength - suffix.Length) + suffix;
            }
            return name;
        }

        private static string Cut(string s, int length)
        {
            s = s.Trim();
            if (s.Length <= length) return s;
            if (char.IsHighSurrogate(s[length - 1])) length--;
            return s.Substring(0, length).TrimEnd();
        }

        private static List<SurfacePreset> List(MapDocument d) => d.Surfaces ?? new List<SurfacePreset>();

        private static IEditCommand Replace(MapDocument d, SurfacePreset old, SurfacePreset with)
        {
            var list = List(d);
            return new SetSurfacePresets(list, list.Select(s => s == old ? with : s).ToList());
        }

        private static IEditCommand WithPieces(MapDocument d, IEditCommand presets, string from, string to)
        {
            var cmds = new List<IEditCommand> { presets };
            for (int i = 0; i < d.Pieces.Count; i++)
            {
                if (string.Equals(d.Pieces[i].Surface, from, StringComparison.OrdinalIgnoreCase))
                    cmds.Add(new SetSurface(i, d.Pieces[i].Surface, to));
                if (string.Equals(d.Pieces[i].EdgeSurface, from, StringComparison.OrdinalIgnoreCase))
                    cmds.Add(new SetSurface(i, d.Pieces[i].EdgeSurface, to, edges: true));
            }
            return new Batch(cmds);
        }

        // The validator's rules, plus the loader's refusal of NaN and Infinity.
        internal static bool CanSave(SurfacePreset p)
        {
            var r = new ValidationResult();
            MapValidator.ValidateSurfaces(r, new List<SurfacePreset> { p });
            var values = new[] { p.Acceleration, p.Friction, p.Grip, p.DriftFriction, p.Magnet, p.MagnetGrab, p.MagnetRelease, p.Slowdown };
            return r.IsValid && values.All(v => !v.HasValue || !float.IsNaN(v.Value) && !float.IsInfinity(v.Value));
        }
    }
}
