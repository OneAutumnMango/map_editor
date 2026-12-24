using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Game.Levels;
using MapEditor.Format;

namespace MapEditor.Discovery
{
    /// <summary>
    /// The maps found on disk: the user folder (<c>BepInEx/config/MapEditor/maps</c>) and package folders
    /// (<c>BepInEx/plugins/**/maps</c>). <see cref="Rescan"/> reloads everything; documents are fresh objects
    /// after each rescan.
    /// </summary>
    public class MapRepository
    {
        public static MapRepository Instance;

        private static readonly IReadOnlyList<MapEntry> NoMaps = new List<MapEntry>();
        private readonly Dictionary<string, MapEntry> _byId = new Dictionary<string, MapEntry>(StringComparer.Ordinal);

        public static string UserMapsDir => Path.Combine(Paths.ConfigPath, "MapEditor", "maps");

        public IReadOnlyList<MapEntry> Maps { get; private set; } = NoMaps;

        /// <summary>
        /// False when the last scan could not check host names (LevelManager and its level list were not available
        /// yet), so it accepted every host. The plugin rescans once the level list exists.
        /// </summary>
        public bool HostsVerified { get; private set; }

        public int LastErrorCount { get; private set; }

        public bool TryGet(string id, out MapEntry entry)
        {
            entry = null;
            return id != null && _byId.TryGetValue(id, out entry);
        }

        public void Rescan()
        {
            var userDir = UserMapsDir;
            try { Directory.CreateDirectory(userDir); }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not create the user maps folder '{userDir}': {e.Message}"); }

            var levels = LevelManager.instance != null ? LevelManager.instance.levels : null;
            HostsVerified = levels != null && levels.Length > 0;
            Func<string, bool> hostExists = name =>
            {
                if (!HostsVerified) return true;
                foreach (var l in levels)
                    if (l != null && l.name == name) return true;
                return false;
            };

            var result = MapFileScanner.Scan(userDir, Paths.PluginPath, hostExists);
            Maps = result.Maps;
            LastErrorCount = result.Errors.Count;
            _byId.Clear();
            foreach (var m in result.Maps) _byId[m.Doc.Id] = m;

            Plugin.Log.LogInfo($"Map scan: {result.Maps.Count} maps found, {result.Errors.Count} errors, {result.Warnings.Count} warnings " +
                               $"(user folder '{userDir}'{(HostsVerified ? "" : "; level list not available yet, hosts not verified")})");
            foreach (var e in result.Errors) Plugin.Log.LogError("Map scan error: " + e);
            foreach (var w in result.Warnings) Plugin.Log.LogWarning("Map scan: " + w);
        }
    }
}
