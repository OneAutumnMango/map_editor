using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Levels;
using MapEditor.Discovery;
using MapEditor.Format;
using MapEditor.Format.Editing;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapEditor.Menu
{
    /// <summary>
    /// Puts every map in <see cref="MapRepository"/> into the game's level select (Classic and Time Trial) as a level
    /// of its own: a runtime <see cref="Level"/> copied from the map's host level (same scene, pictures and surface),
    /// named after the map and appended to <c>LevelManager.levels</c> after the stock levels. Picking one makes the
    /// map the <see cref="Patches.InitLevelPatch.PendingMap"/> and selects its stock host level in the game's place
    /// (<see cref="SelectLevelPatch"/>), so the race loads the host scene and the mod builds the map on it, and online
    /// clients are only ever sent stock level names. Unfinished maps (no finish marker) go to
    /// <c>LevelManager.lockedLevels</c> instead, so the game shows them greyed out and cannot start them.
    ///
    /// Code that needs the real levels (host lookup, piece harvest) uses <see cref="Stock"/>.
    /// </summary>
    public static class CustomLevels
    {
        private static LevelManager _owner;
        private static Level[] _stock;
        private static Level[] _stockLocked;
        private static readonly Dictionary<Level, MapEntry> MapByLevel = new Dictionary<Level, MapEntry>();

        /// <summary>How many map entries follow the stock levels in <c>LevelManager.levels</c>.</summary>
        public static int ListedMaps { get; private set; }

        /// <summary>The game's own levels (without the map entries), or null when there is no LevelManager yet.</summary>
        public static Level[] Stock()
        {
            var lm = LevelManager.instance;
            if (lm == null || lm.levels == null) return null;
            Capture(lm);
            return _stock;
        }

        /// <summary>True when <paramref name="level"/> is a map entry made by <see cref="Sync"/>.</summary>
        public static bool IsCustom(Level level) => level != null && MapByLevel.ContainsKey(level);

        public static bool TryGetMap(Level level, out MapEntry entry)
        {
            entry = null;
            return level != null && MapByLevel.TryGetValue(level, out entry);
        }

        /// <summary>The stock level a map's <c>host</c> names (its <c>Level</c> name or scene name), or null.</summary>
        public static Level StockHost(string host)
        {
            var stock = Stock();
            if (stock == null || string.IsNullOrEmpty(host)) return null;
            foreach (var l in stock)
                if (l != null && (l.name == host || SceneOf(l) == host)) return l;
            return null;
        }

        /// <summary>The stock level whose scene is <paramref name="scene"/>, or null.</summary>
        public static Level StockForScene(string scene)
        {
            var stock = Stock();
            if (stock == null || string.IsNullOrEmpty(scene)) return null;
            foreach (var l in stock)
                if (l != null && SceneOf(l) == scene) return l;
            return null;
        }

        private static string SceneOf(Level l) =>
            string.IsNullOrEmpty(l.sceneName) ? null : Path.GetFileNameWithoutExtension(l.sceneName);

        private static void Capture(LevelManager lm)
        {
            if (_owner == lm && _stock != null) return;
            _owner = lm;
            // A new LevelManager starts from its serialized (stock) list; entries left in it by an old one are dropped.
            _stock = lm.levels.Where(l => l != null && !MapByLevel.ContainsKey(l)).ToArray();
            _stockLocked = lm.lockedLevels?.Where(l => l != null && !MapByLevel.ContainsKey(l)).ToArray() ?? Array.Empty<Level>();
        }

        /// <summary>
        /// Rebuilds <c>LevelManager.levels</c> and <c>lockedLevels</c> as the stock levels followed by one entry per
        /// finished and unfinished map respectively. A client in someone else's session gets the stock lists only, so
        /// its level select indices match the host's stock levels (the host's map entries then show no highlight on the
        /// client; the host's map is still built for it).
        /// </summary>
        public static void Sync(string why)
        {
            var lm = LevelManager.instance;
            if (lm == null || lm.levels == null) return;
            Capture(lm);

            foreach (var old in MapByLevel.Keys.ToList())
                if (old) Object.Destroy(old);
            MapByLevel.Clear();

            var list = new List<Level>(_stock);
            var locked = new List<Level>(_stockLocked);
            var nm = NetworkManager.Singleton;
            bool client = nm != null && nm.IsListening && !nm.IsServer;
            var repo = MapRepository.Instance;
            if (!client && repo != null)
            {
                var names = new HashSet<string>(_stock.Concat(_stockLocked).Where(l => l != null).Select(l => l.name?.Trim()), StringComparer.OrdinalIgnoreCase);
                foreach (var entry in repo.Maps.OrderBy(m => m.Doc.Name ?? m.Doc.Id, StringComparer.OrdinalIgnoreCase))
                {
                    var host = StockHost(entry.Doc.Host);
                    if (host == null)
                    {
                        Plugin.Log.LogWarning($"Map '{entry.Doc.Id}' is not in the level select: its host level '{entry.Doc.Host}' does not exist");
                        continue;
                    }
                    // Unique: the name is shown and keys the game's ghost files and best-time list.
                    var level = Make(entry, host, MenuLists.UniqueName(SafeName(entry.Doc.Name), entry.Doc.Id, names));
                    MapByLevel[level] = entry;
                    (entry.Unfinished ? locked : list).Add(level);
                }
            }
            lm.levels = list.ToArray();
            lm.lockedLevels = locked.ToArray();
            int unfinished = locked.Count - _stockLocked.Length;
            Plugin.Log.LogInfo($"Level select: {_stock.Length} stock levels + {MapByLevel.Count - unfinished} maps, {unfinished} unfinished ({why}{(client ? "; client session, maps hidden" : "")})");
            ListedMaps = MapByLevel.Count - unfinished;
            Network.MapSync.OnLevelListChanged();
        }

        // The game builds ghost file paths from the level name (Path.Combine throws on some characters).
        private static string SafeName(string name)
        {
            if (name == null) return null;
            var invalid = Path.GetInvalidFileNameChars();
            return new string(name.Where(c => !char.IsControl(c) && Array.IndexOf(invalid, c) < 0).ToArray()).Trim();
        }

        private static Level Make(MapEntry entry, Level host, string name)
        {
            var level = ScriptableObject.CreateInstance<Level>();
            level.hideFlags = HideFlags.DontUnloadUnusedAsset;
            ((Object)level).name = "MapEditor_" + entry.Doc.Id;
            level.name = name; // Level's own 'name' field (it hides Object.name): the shown name
            level.sceneName = host.sceneName;
            level.previewImage = host.previewImage;
            level.thumbnailImage = host.thumbnailImage;
            level.biomeSurface = host.biomeSurface;
            level.previewMeshes = MapPreview.Get(entry) ?? host.previewMeshes;
            level.surfaceTileCount = host.surfaceTileCount;
            level.difficulty = Math.Max(1, entry.Doc.Difficulty);
            level.inGameStats = new Level.LevelInGameStats { isReversible = entry.Doc.IsReversible };
            // ghostUnlockableContent stays empty: a map entry unlocks nothing.
            return level;
        }
    }
}
