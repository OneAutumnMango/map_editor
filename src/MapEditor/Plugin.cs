using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using BepInEx.Unity.Mono.Configuration;
using Game.Levels;
using HarmonyLib;
using MapEditor.Discovery;
using MapEditor.Patches;
using UnityEngine;

namespace MapEditor
{
    [BepInPlugin("slipskid.mapeditor", "MapEditor", "0.1.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        internal static ManualLogSource Log;
        public static Harmony Harmony;

        public static ConfigEntry<string> ActiveMap;
        public static ConfigEntry<KeyboardShortcut> ListMapsKey;

        private bool _rescanWhenLevelsKnown;
        private bool _reloadingConfig;
        private bool _warnedJoinWhileBuilt;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            ActiveMap = Config.Bind("General", "ActiveMap", "",
                "Id of the map to build when its host level loads (see the map scan in the log; press the list key to list them). Empty = stock levels. After editing this file, press the list key in game to reload it; the change applies from the next race or round (or restart the game).");
            ListMapsKey = Config.Bind("General", "ListMapsKey", new KeyboardShortcut(KeyCode.F8),
                "Reloads this config file, rescans the map folders and logs every map found as: id | name | host | file.");
            ActiveMap.SettingChanged += (_, __) => OnActiveMapChanged();

            Harmony = new Harmony("slipskid.mapeditor");
            Harmony.PatchAll(typeof(Plugin).Assembly);
            Catalog.LevelHarvester.Init(this);

            MapRepository.Instance = new MapRepository();
            Rescan("startup");
            Log.LogInfo("MapEditor 0.1.0 loaded");
        }

        private void Update()
        {
            try
            {
                // The level list lives on LevelManager, which may not exist yet in Awake: validate hosts once it does.
                if (_rescanWhenLevelsKnown && LevelsKnown())
                {
                    _rescanWhenLevelsKnown = false;
                    Rescan("level list now available");
                }

                WarnIfJoinedWhileBuilt();

                if (ListMapsKey.Value.IsDown())
                {
                    ReloadConfig();
                    Rescan("list key");
                    LogMapList();
                }
            }
            catch (Exception e)
            {
                Log.LogError($"MapEditor update failed: {e}");
            }
        }

        /// <summary>
        /// A player joining (or the session turning online) while a map is built cannot be handled live: there is
        /// no rebuild. Warn once; the next InitLevel then ignores the map and restores the stock level.
        /// </summary>
        private void WarnIfJoinedWhileBuilt()
        {
            var built = InitLevelPatch.BuiltMapId;
            if (built == null || !InitLevelPatch.IsOnlineSession())
            {
                _warnedJoinWhileBuilt = false;
                return;
            }
            if (_warnedJoinWhileBuilt) return;
            _warnedJoinWhileBuilt = true;
            Log.LogWarning($"Online session while map '{built}' is built (another player joined): map stays until next round");
        }

        private static bool LevelsKnown() =>
            LevelManager.instance != null && LevelManager.instance.levels != null && LevelManager.instance.levels.Length > 0;

        /// <summary>
        /// BepInEx 6 has no config file watcher, so edits to the cfg are only seen after an explicit Reload. Reload
        /// fires SettingChanged for changed entries; that handler is muted here because the Rescan that follows
        /// re-applies ActiveMap (against the fresh map list) exactly once.
        /// </summary>
        private void ReloadConfig()
        {
            var before = NormalizedActiveMap();
            _reloadingConfig = true;
            try { Config.Reload(); }
            catch (Exception e) { Log.LogError($"Config reload failed: {e}"); }
            finally { _reloadingConfig = false; }
            var after = NormalizedActiveMap();
            if (before != after)
                Log.LogInfo($"ActiveMap changed in the config: '{before}' -> '{after}'; applies from the next race or round");
        }

        /// <summary>ActiveMap trimmed and lower-cased (map ids are lowercase, see MapValidator); empty when unset.</summary>
        private static string NormalizedActiveMap() => (ActiveMap.Value ?? "").Trim().ToLowerInvariant();

        private void Rescan(string why)
        {
            Log.LogInfo($"Rescanning maps ({why})");
            MapRepository.Instance.Rescan();
            _rescanWhenLevelsKnown = !MapRepository.Instance.HostsVerified;
            ApplyActiveMap();
        }

        private void LogMapList()
        {
            var maps = MapRepository.Instance.Maps;
            Log.LogInfo($"{maps.Count} maps available:");
            foreach (var m in maps)
                Log.LogInfo($"{m.Doc.Id} | {m.Doc.Name} | {m.Doc.Host} | {m.FilePath}");
            var active = NormalizedActiveMap();
            Log.LogInfo(string.IsNullOrEmpty(active)
                ? "ActiveMap is not set"
                : $"ActiveMap = '{active}' ({(InitLevelPatch.PendingMap != null ? "pending for the next round" : "not found")})");
        }

        private void OnActiveMapChanged()
        {
            if (_reloadingConfig) return;
            try
            {
                ApplyActiveMap();
                var level = UnityEngine.Object.FindObjectOfType<LevelDefinition>();
                Log.LogInfo(level != null
                    ? $"ActiveMap changed during a round on '{level.gameObject.scene.name}': applies next round (no live rebuild)"
                    : "ActiveMap changed: applies at the next race");
            }
            catch (Exception e)
            {
                Log.LogError($"ActiveMap change failed: {e}");
            }
        }

        /// <summary>Sets <see cref="InitLevelPatch.PendingMap"/> from the ActiveMap config and the repository.</summary>
        private static void ApplyActiveMap()
        {
            var id = NormalizedActiveMap();
            if (string.IsNullOrEmpty(id))
            {
                InitLevelPatch.PendingMap = null;
                Log.LogInfo("ActiveMap not set; levels play stock");
            }
            else if (MapRepository.Instance.TryGet(id, out var entry))
            {
                InitLevelPatch.PendingMap = entry.Doc;
                Log.LogInfo($"ActiveMap '{id}' pending for host '{entry.Doc.Host}' ({entry.Doc.Name}, {entry.FilePath})");
            }
            else
            {
                InitLevelPatch.PendingMap = null;
                Log.LogWarning($"ActiveMap '{id}' not found");
            }
        }
    }
}
