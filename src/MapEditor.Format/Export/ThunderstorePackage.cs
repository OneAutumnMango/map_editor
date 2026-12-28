using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MapEditor.Format.Editing;
using MapEditor.Format.Records;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MapEditor.Format.Export
{
    /// <summary>
    /// Builds the Thunderstore zip of one map. The zip is written by hand with stored (uncompressed) entries: the
    /// game's Mono has no <c>System.IO.Compression.dll</c>, so <c>ZipArchive</c> would not load there.
    /// </summary>
    public static class ThunderstorePackage
    {
        private const string BepInExPack = "SlipSkid_Modding-BepInExPack_SlipSkid-6.0.697";
        private const int MaxNameLength = 128;
        private const int MaxDescriptionLength = 250;

        private static readonly Regex NotNameRegex = new Regex("[^A-Za-z0-9]+", RegexOptions.CultureInvariant);
        private static readonly Regex VersionRegex = new Regex(@"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);
        private static readonly Regex DependencyRegex = new Regex(@"\A[A-Za-z0-9_]+-[A-Za-z0-9_]+-[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);

        /// <summary>The map name reduced to <c>[A-Za-z0-9_]</c>, else the id reduced the same way.</summary>
        public static string PackageName(MapDocument d)
        {
            string name = Reduce(d.Name);
            if (name.Length == 0) name = Reduce(d.Id);
            if (name.Length == 0) throw new InvalidOperationException("the map name needs a letter or a digit");
            return name;
        }

        private static string Reduce(string s)
        {
            s = NotNameRegex.Replace(s ?? "", "_").Trim('_');
            return s.Length <= MaxNameLength ? s : s.Substring(0, MaxNameLength).TrimEnd('_');
        }

        private static string Version(MapDocument d)
        {
            if (d.Version == null || !VersionRegex.IsMatch(d.Version))
                throw new InvalidOperationException($"the version '{d.Version}' must be like 1.0.0");
            return d.Version;
        }

        /// <summary><c>&lt;Name&gt;-&lt;version&gt;.zip</c>: safe as a file name whatever the map holds.</summary>
        public static string ZipName(MapDocument d) => PackageName(d) + "-" + Version(d) + ".zip";

        private static string Description(MapDocument d)
        {
            string s = d.Description;
            if (string.IsNullOrWhiteSpace(s)) return "A MapEditor map";
            if (s.Length <= MaxDescriptionLength) return s;
            int length = MaxDescriptionLength;
            if (char.IsHighSurrogate(s[length - 1])) length--;
            return s.Substring(0, length);
        }

        /// <summary><paramref name="modDependency"/> (<c>Author-Name-1.2.3</c>) is added when not blank.</summary>
        public static string Manifest(MapDocument d, string modDependency)
        {
            var dependencies = new JArray(BepInExPack);
            string mod = modDependency?.Trim();
            if (!string.IsNullOrEmpty(mod))
            {
                if (!DependencyRegex.IsMatch(mod))
                    throw new InvalidOperationException($"[Export] ModDependency '{mod}' must look like Author-Name-1.2.3");
                dependencies.Add(mod);
            }
            return new JObject
            {
                ["name"] = PackageName(d),
                ["version_number"] = Version(d),
                ["website_url"] = "",
                ["description"] = Description(d),
                ["dependencies"] = dependencies,
            }.ToString(Formatting.Indented);
        }

        /// <summary>
        /// Writes the zip to <paramref name="zipPath"/>, replacing an older one. Holds only this map: the document,
        /// the author ghost of its current layout next to <paramref name="mapFile"/>, and the generated files.
        /// </summary>
        /// <exception cref="InvalidOperationException">The map cannot be exported; the message says why.</exception>
        public static void Write(string zipPath, MapDocument d, string mapFile, byte[] iconPng, string modDependency)
        {
            CheckShareable(d, mapFile);
            if (iconPng == null || iconPng.Length == 0) throw new InvalidOperationException("there is no icon");

            string packed = "plugins/maps/" + MapFileRules.FileNameFor(d.Id);
            var entries = new List<KeyValuePair<string, byte[]>>
            {
                Entry("manifest.json", Manifest(d, modDependency)),
                new KeyValuePair<string, byte[]>("icon.png", iconPng),
                Entry("README.md", Readme(d)),
                Entry(packed, MapSerializer.Save(d)),
            };
            string ghost = RecordPaths.Author(mapFile, d);
            if (File.Exists(ghost))
                entries.Add(new KeyValuePair<string, byte[]>(RecordPaths.Author(packed, d), File.ReadAllBytes(ghost)));

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath)));
            string tmp = zipPath + ".tmp";
            try
            {
                using (var file = File.Create(tmp)) WriteStoredZip(file, entries);
                if (File.Exists(zipPath)) File.Delete(zipPath);
                File.Move(tmp, zipPath);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            }
        }

        /// <summary>Throws unless the map is finished, valid and saved, so it can be given to someone else.</summary>
        internal static void CheckShareable(MapDocument d, string mapFile)
        {
            if (MapFileRules.IsUnfinished(d)) throw new InvalidOperationException("the map has no finish marker");
            var error = MapValidator.Validate(d).Issues.FirstOrDefault(i => i.IsError);
            if (error != null) throw new InvalidOperationException(error.Path + ": " + error.Message);
            // The id names files and zip entries: valid ids have no path separators.
            if (MapFileRules.IsReservedName(d.Id)) throw new InvalidOperationException($"'{d.Id}' is a reserved file name");
            if (mapFile == null || !File.Exists(mapFile)) throw new InvalidOperationException("save the map first");
        }

        private static KeyValuePair<string, byte[]> Entry(string name, string text) =>
            new KeyValuePair<string, byte[]>(name, new UTF8Encoding(false).GetBytes(text));

        private static string Readme(MapDocument d)
        {
            string OneLine(string s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();
            string author = OneLine(d.Author);
            return "# " + OneLine(d.Name) + "\n\n" + OneLine(Description(d)) + "\n\n" +
                   "A map for Slip & Skid made with MapEditor" + (author.Length > 0 ? ", by " + author : "") + ".\n";
        }

        // ------------------------------------------------------------ zip (stored entries, no zip64)

        private static void WriteStoredZip(Stream stream, List<KeyValuePair<string, byte[]>> entries)
        {
            const ushort version = 20, utf8Names = 0x0800, stored = 0;
            var now = DateTime.Now;
            ushort time = (ushort)(now.Hour << 11 | now.Minute << 5 | now.Second / 2);
            ushort date = (ushort)(Math.Max(0, now.Year - 1980) << 9 | now.Month << 5 | now.Day);
            var w = new BinaryWriter(stream); // little-endian, as zip is
            var directory = new MemoryStream();
            var c = new BinaryWriter(directory);

            foreach (var entry in entries)
            {
                byte[] name = Encoding.UTF8.GetBytes(entry.Key);
                uint offset = (uint)stream.Position, crc = Crc32(entry.Value), size = (uint)entry.Value.Length;

                w.Write(0x04034b50u);
                w.Write(version); w.Write(utf8Names); w.Write(stored); w.Write(time); w.Write(date);
                w.Write(crc); w.Write(size); w.Write(size);
                w.Write((ushort)name.Length); w.Write((ushort)0);
                w.Write(name);
                w.Write(entry.Value);

                c.Write(0x02014b50u);
                c.Write(version); c.Write(version); c.Write(utf8Names); c.Write(stored); c.Write(time); c.Write(date);
                c.Write(crc); c.Write(size); c.Write(size);
                c.Write((ushort)name.Length);
                c.Write((ushort)0); c.Write((ushort)0); c.Write((ushort)0); c.Write((ushort)0); // extra, comment, disk, attributes
                c.Write(0u); // external attributes
                c.Write(offset);
                c.Write(name);
            }

            uint start = (uint)stream.Position, length = (uint)directory.Length;
            w.Write(directory.ToArray());
            w.Write(0x06054b50u);
            w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)entries.Count); w.Write((ushort)entries.Count);
            w.Write(length); w.Write(start);
            w.Write((ushort)0);
            w.Flush();
        }

        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
            }
            return ~crc;
        }
    }
}
