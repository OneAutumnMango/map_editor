using Game.Levels;
using HarmonyLib;
using MapMaker.Building;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// A locked surface preset stays as the map made it: traps and round modifiers that change a road's surface skip
    /// it, and the trap's preview does not light it up.
    /// </summary>
    [HarmonyPatch]
    internal static class LockedSurfacePatch
    {
        [HarmonyPrefix, HarmonyPatch(typeof(LevelManager), "SwapSurfaceLocal")]
        private static bool BeforeSwap(LevelTileObject levelTileObject) => !Locked(levelTileObject);

        [HarmonyPrefix, HarmonyPatch(typeof(LevelManager), "RenderRoadTilesAsTarget")]
        private static bool BeforePreview(LevelTileObject __0) => !Locked(__0);

        private static bool Locked(LevelTileObject tile)
        {
            var info = tile ? tile.GetComponent<SurfaceInfo>() : null;
            return info && SurfaceRegistry.PresetOf(info.surface) is { Locked: true };
        }
    }
}
