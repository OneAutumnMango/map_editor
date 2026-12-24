using System.Linq;
using Game.Levels;
using HarmonyLib;
using MapEditor.Catalog;
using UnityEngine;

namespace MapEditor.Patches
{
    /// <summary>
    /// Skips lifecycle methods of game singletons/registrars for objects in the scene being harvested
    /// (guard list from docs/notes/poc-findings.md). Only methods a type declares are patched.
    /// </summary>
    internal static class HarvestGuardPatches
    {
        internal static readonly string[] GuardTypes =
        {
            "Game.Levels.LevelManager", "Game.Levels.LevelDefinition", "Game.CheckPoint",
            "Game.StartLine", "Game.FinishLine", "Game.EndGamePlatform",
            "Obstacles.Obstacle", "Obstacles.ScorePointZone", "Obstacles.SpeedCamera",
            "World.GravityShape", "UI.SplitScreenObject",
            "Sounds.MusicManager", "CameraUtils.CameraManager", "Obstacles.ObstacleManager",
            "World.SurfaceManager", "Effects.SkidMarkGenerator", "Game.TutorialDefinition",
            "CameraUtils.CinemachineOrbitalInputBind", "Effects.TrailCameraShaderValuesAssigner",
        };

        // OnDisable/OnDestroy too: root deactivation and unload call them, and a skipped
        // OnEnable must pair with a skipped OnDisable.
        private static readonly string[] GuardMethods = { "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy" };

        internal static void Apply(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(HarvestGuardPatches), nameof(Prefix));
            var asm = typeof(LevelManager).Assembly;
            int total = 0;
            foreach (var typeName in GuardTypes)
            {
                var type = asm.GetType(typeName);
                if (type == null) { Plugin.Log.LogWarning($"Harvest guard: type not found: {typeName}"); continue; }
                foreach (var m in GuardMethods)
                {
                    var mi = AccessTools.GetDeclaredMethods(type).FirstOrDefault(x => x.Name == m && x.GetParameters().Length == 0);
                    if (mi == null) continue;
                    harmony.Patch(mi, prefix: prefix);
                    total++;
                }
            }
            Plugin.Log.LogInfo($"Harvest guards: patched {total} methods on {GuardTypes.Length} types");
        }

        // Compare by scene handle so a loaded host level with the same name is never affected.
        // The handle is known right after LoadSceneAsync starts; the name is only a fallback if it is not.
        internal static bool ShouldSkip(Component c)
        {
            if (!LevelHarvester.IsHarvesting || c == null) return false;
            var scene = c.gameObject.scene;
            return LevelHarvester.HarvestingSceneHandle != 0
                ? scene.handle == LevelHarvester.HarvestingSceneHandle
                : scene.name == LevelHarvester.HarvestingScene;
        }

        private static bool Prefix(Component __instance) => !ShouldSkip(__instance);
    }
}
