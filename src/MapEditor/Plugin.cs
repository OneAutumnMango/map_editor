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
            Log.LogInfo("MapEditor 0.1.0 loaded");
        }
    }
}
