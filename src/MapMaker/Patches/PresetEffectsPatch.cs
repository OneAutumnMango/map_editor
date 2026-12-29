using System.Collections.Generic;
using Effects;
using HarmonyLib;
using MapMaker.Building;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// The car looks up its surface effects by surface object, so a preset's copy would have none: give it the entries
    /// of its base.
    /// </summary>
    [HarmonyPatch(typeof(CarEffects))]
    internal static class PresetEffectsPatch
    {
        [HarmonyPrefix, HarmonyPatch("SurfaceChange")]
        private static void SurfaceChange(Surface current, Surface previous,
            Dictionary<Surface, CarEffects.SurfaceEffect> ____surfaceEffects,
            Dictionary<Surface, CarEffects.GroundedEffectCollection> ____groundedEffects)
        {
            foreach (var surface in new[] { current, previous })
            {
                Share(____surfaceEffects, surface);
                Share(____groundedEffects, surface);
            }
        }

        [HarmonyPrefix, HarmonyPatch(nameof(CarEffects.Ground))]
        private static void Ground(CarEffects __instance,
            Dictionary<Surface, CarEffects.GroundedEffectCollection> ____groundedEffects) =>
            Share(____groundedEffects, __instance.car.CurrentSurface);

        private static void Share<T>(Dictionary<Surface, T> effects, Surface surface)
        {
            var from = SurfaceRegistry.BaseOf(surface);
            if (from && effects != null && effects.TryGetValue(from, out var effect)) effects[surface] = effect;
        }
    }
}
