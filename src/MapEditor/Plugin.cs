using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using HarmonyLib;

namespace MapEditor
{
    [BepInPlugin("slipskid.mapeditor", "MapEditor", "0.1.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        internal static ManualLogSource Log;
        public static Harmony Harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Harmony = new Harmony("slipskid.mapeditor");
            Harmony.PatchAll();
            Catalog.LevelHarvester.Init(this);
            LoadTestMap(); // TEMP: replaced by Task 9
            Log.LogInfo("MapEditor 0.1.0 loaded");
        }

        // TEMP: replaced by Task 9 (ActiveMap config + map repository).
        private void LoadTestMap()
        {
            var path = Config.Bind("Debug", "TestMapPath", "",
                "TEMP (until ActiveMap exists): absolute path of a .ssmap.json to build when its host level loads.").Value;
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var doc = Format.MapSerializer.Load(File.ReadAllText(path));
                Patches.InitLevelPatch.PendingMap = doc;
                Log.LogInfo($"Test map '{doc.Id}' pending for host '{doc.Host}'");
            }
            catch (Exception e)
            {
                Log.LogError($"Test map '{path}' could not be loaded: {e.Message}");
            }
        }
    }
}
