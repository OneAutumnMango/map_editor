using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using BepInEx.Unity.Mono.Configuration;
using HarmonyLib;
using MapMaker.Discovery;
using MapMaker.Patches;
using Menus;
using UnityEngine;

namespace MapMaker
{
    [BepInPlugin("slipskid.mapmaker", "MapMaker", BuildInfo.Version)]
    // The mod's old name: with both installed every patch would run twice.
    [BepInIncompatibility("slipskid.mapeditor")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        internal static ManualLogSource Log;
        public static Harmony Harmony;

        public static ConfigEntry<KeyboardShortcut> ListMapsKey;
        public static ConfigEntry<KeyboardShortcut> EditorTestDriveKey;
        public static ConfigEntry<KeyboardShortcut> PresetPanelKey;
        public static ConfigEntry<bool> DebugSnapLog;
        public static ConfigEntry<int> PaletteColumns;
        public static ConfigEntry<int> PaletteScrollSpeed;
        public static ConfigEntry<bool> PaletteExpanded;
        public static ConfigEntry<string> PaletteFavourites;
        public static ConfigEntry<string> PaletteRecent;
        public static ConfigEntry<float> SnapRange;
        public static ConfigEntry<float> InspectorX;
        public static ConfigEntry<float> InspectorY;
        public static ConfigEntry<float> PresetPanelX;
        public static ConfigEntry<float> PresetPanelY;
        public static ConfigEntry<bool> TestDriveInfiniteJumps;
        public static ConfigEntry<bool> TestDriveInfiniteDashes;
        public static ConfigEntry<bool> TestDriveMagmaImmunity;

        public static ConfigEntry<string> ExportModDependency;

        private bool _rescanWhenLevelsKnown;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // Before anything reads the settings or the maps folder.
            try { if (Format.LegacyData.Adopt(Paths.ConfigPath)) Config.Reload(); }
            catch (Exception e) { Log.LogError($"Taking over the MapEditor maps and settings failed: {e}"); }

            ListMapsKey = Config.Bind("General", "ListMapsKey", new KeyboardShortcut(KeyCode.F8),
                "Reloads this config file, rescans the map folders and logs every map found as: id | name | host | file.");
            EditorTestDriveKey = Config.Bind("Editor", "TestDriveKey", new KeyboardShortcut(KeyCode.F5),
                "In the editor: test drive the map from the cursor (the Test drive button starts from the Start marker). While test driving, this key returns to the editor.");
            PresetPanelKey = Config.Bind("Editor", "PresetPanelKey", new KeyboardShortcut(KeyCode.F6),
                "In the editor and while test driving: opens and closes the Surfaces panel, where the map's own surfaces are made and tuned.");

            InspectorX = Config.Bind("Editor", "SelectionPanelX", 0f, "How far the Selection panel was dragged sideways.");
            InspectorY = Config.Bind("Editor", "SelectionPanelY", 0f, "How far the Selection panel was dragged up or down.");
            PresetPanelX = Config.Bind("Editor", "SurfacePanelX", 0f, "How far the surface editor was dragged sideways.");
            PresetPanelY = Config.Bind("Editor", "SurfacePanelY", 0f, "How far the surface editor was dragged up or down.");
            SnapRange = Config.Bind("Editor", "SnapRange", 10f,
                new ConfigDescription("In metres. Anchor snap (G): the widest gap between the two ends being joined. Surface snap (Shift): how far below the piece the surface may be. Beyond it the piece doesn't snap.",
                    new AcceptableValueRange<float>(1f, 100f)));
            DebugSnapLog = Config.Bind("Editor", "DebugSnapLog", false,
                "Logs the anchor snap in detail: every piece's faces once, and for each anchor snap (G) outcome why each nearby piece's face pairs were or weren't usable. Off: one line when the joined piece or face changes.");

            PaletteColumns = Config.Bind("Palette", "Columns", 3,
                new ConfigDescription("Card columns in the editor's piece palette.", new AcceptableValueRange<int>(2, 6)));
            PaletteScrollSpeed = Config.Bind("Palette", "ScrollSpeed", 2,
                new ConfigDescription("Mouse wheel speed in the piece palette.", new AcceptableValueRange<int>(1, 5)));
            PaletteExpanded = Config.Bind("Palette", "Expanded", false,
                "Double-width piece palette: the tree on the left, the cards on the right.");
            PaletteFavourites = Config.Bind("Palette", "Favourites", "",
                "Pieces starred in the piece palette (ids separated by |).");
            PaletteRecent = Config.Bind("Palette", "Recent", "",
                "The last pieces picked in the editor, newest first (ids separated by |).");
            TestDriveInfiniteJumps = Config.Bind("TestDrive", "InfiniteJumps", false,
                "While test driving in the editor: jump any number of times, also in the air (I toggles it). Real races are unaffected.");
            TestDriveInfiniteDashes = Config.Bind("TestDrive", "InfiniteDashes", false,
                "While test driving in the editor: dashes never run out (O toggles it). Real races are unaffected.");

            TestDriveMagmaImmunity = Config.Bind("TestDrive", "MagmaImmunity", false,
                "While test driving in the editor: magma does not kill (P toggles it). Real races are unaffected.");

            ExportModDependency = Config.Bind("Export", "ModDependency", "",
                "The MapMaker package as a Thunderstore dependency (Author-Name-1.2.3), added to the manifest of exported maps.");

            Harmony = new Harmony("slipskid.mapmaker");
            Harmony.PatchAll(typeof(Plugin).Assembly);
            Catalog.LevelHarvester.Init(this);
            MapMaker.Editor.EditorController.Init(gameObject);

            MapRepository.Instance = new MapRepository();
            Rescan("startup");
            Log.LogInfo($"MapMaker {BuildInfo.Version} loaded");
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

                // Online map sync; also warns when a player joins while a map is built.
                Network.MapSync.Update();
                Menu.EditorLauncher.Tick();

                if (Input.Keys.WasPressed(ListMapsKey.Value))
                {
                    ReloadConfig();
                    Rescan("list key");
                    LogMapList();
                }
            }
            catch (Exception e)
            {
                Log.LogError($"MapMaker update failed: {e}");
            }
        }

        private static bool LevelsKnown() => Menu.CustomLevels.Stock()?.Length > 0;

        /// <summary>BepInEx 6 has no config file watcher, so edits to the cfg are only seen after an explicit Reload.</summary>
        private void ReloadConfig()
        {
            try { Config.Reload(); }
            catch (Exception e) { Log.LogError($"Config reload failed: {e}"); }
        }

        /// <summary>Rescans the map folders and refreshes what uses them (also used by the editor after a save).</summary>
        internal void Rescan(string why)
        {
            Log.LogInfo($"Rescanning maps ({why})");
            MapRepository.Instance.Rescan();
            _rescanWhenLevelsKnown = !MapRepository.Instance.HostsVerified;
            RefreshAfterRescan(why);
        }

        private void LogMapList()
        {
            var maps = MapRepository.Instance.Maps;
            Log.LogInfo($"{maps.Count} maps available:");
            foreach (var m in maps)
                Log.LogInfo($"{m.Doc.Id} | {m.Doc.Name} | {m.Doc.Host} | {m.FilePath}");
        }

        /// <summary>
        /// Points <see cref="InitLevelPatch.PendingMap"/> (the level select's pick) at the freshly loaded document
        /// with the same id, or clears it if the id is gone, and rebuilds the level select's map entries.
        /// </summary>
        private static void RefreshAfterRescan(string why)
        {
            var pending = InitLevelPatch.PendingMap;
            if (pending != null)
                InitLevelPatch.PendingMap = MapRepository.Instance.TryGet(pending.Id, out var entry) ? entry.Doc : null;
            Network.MapSync.OnLocalMapChanged();
            try
            {
                // Never while the level select shows its list; it syncs again when next opened.
                if (LevelSelect.instance == null || !LevelSelect.instance.isActiveAndEnabled)
                {
                    Menu.MapPreview.Clear();
                    Menu.CustomLevels.Sync("rescan: " + why);
                }
            }
            catch (Exception e) { Log.LogError($"Refreshing the maps in the level select failed: {e}"); }
        }
    }
}
