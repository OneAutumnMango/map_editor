using System.Collections.Generic;
using System.Linq;
using Game.Levels;
using HarmonyLib;
using MapMaker.Building;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// The most common tile surface picks the level's sky, fog, ambience and rush mode scenery. Counts a preset's copy
    /// as its base, then picks again by the game's own rules.
    /// </summary>
    [HarmonyPatch(typeof(LevelDefinition), "CountTilesSurfaces")]
    internal static class PresetBiomePatch
    {
        private const int MinTiles = 5; // the game's: with fewer, the level's default surface is used

        private static void Postfix(LevelDefinition __instance, Dictionary<Surface, int> ____tilesSurfaceCount,
            ref Surface ____maxSurfaceTileCount)
        {
            if (!____tilesSurfaceCount.Keys.Any(SurfaceRegistry.IsCopy)) return;

            var counts = ____tilesSurfaceCount.ToList();
            ____tilesSurfaceCount.Clear();
            foreach (var pair in counts)
            {
                var surface = SurfaceRegistry.BaseOf(pair.Key) ?? pair.Key;
                ____tilesSurfaceCount.TryGetValue(surface, out int n);
                ____tilesSurfaceCount[surface] = n + pair.Value;
            }

            int most = 0;
            ____maxSurfaceTileCount = null;
            foreach (var pair in ____tilesSurfaceCount)
            {
                if (pair.Value <= most || __instance.surfaceToIgnoreDuringCount.Contains(pair.Key)) continue;
                ____maxSurfaceTileCount = pair.Key;
                most = pair.Value;
            }
            if (most < MinTiles) ____maxSurfaceTileCount = __instance.defaultSurfaceTileCount;
        }
    }
}
