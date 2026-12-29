using System;
using System.Collections.Generic;
using HarmonyLib;
using Player;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// From one magma block to the next the surface stays the same, so the game leaves the kill timer alone. A magma
    /// preset is a surface of its own: here the running timer is handed to it, and the game again sees nothing to do.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController))]
    internal static class MagmaCarryOverPatch
    {
        private static readonly AccessTools.FieldRef<CarModifier.CarModifierInstance, object> Applier =
            AccessTools.FieldRefAccess<CarModifier.CarModifierInstance, object>("applier");

        private static readonly Action<SphereCarController, Surface> SetSurface =
            AccessTools.MethodDelegate<Action<SphereCarController, Surface>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.CurrentSurface)));

        /// <summary>Puts the car on the default surface, as the game does when it enables it, dropping the old one's
        /// modifiers.</summary>
        public static void LeaveSurface(SphereCarController car) => SetSurface(car, SurfaceManager.DefaultSurface);

        // Before the game drops the old surface's modifiers and adds the new one's: the timer then belongs to the new
        // surface, so it is not dropped, and the game refuses a second one for the same surface.
        [HarmonyPrefix, HarmonyPatch("SurfaceChange")]
        private static void HandOver(Surface current, Surface previous, List<CarModifier.CarModifierInstance> ____modifierStack)
        {
            if (!current || current.carModifiers == null) return;
            foreach (var m in ____modifierStack)
                if (m != null && m.reference.killOnEnd && ReferenceEquals(m.applier, previous) &&
                    Array.IndexOf(current.carModifiers, m.reference) >= 0 && !current.carModifiersToIgnore.Contains(m.reference))
                    Applier(m) = current;
        }

        // Death and the finish clear the modifiers but not the surface, so the same magma would not start them again.
        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.Kill))]
        private static void Killed(SphereCarController __instance) => LeaveSurface(__instance);

        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.FinishRace))]
        private static void Finished(SphereCarController __instance) => LeaveSurface(__instance);
    }
}
