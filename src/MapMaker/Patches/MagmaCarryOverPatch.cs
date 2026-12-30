using System;
using System.Collections.Generic;
using HarmonyLib;
using MapMaker.Building;
using Player;
using UnityEngine;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// From one magma block to the next the surface stays the same, so the game leaves the kill timer alone. A magma
    /// preset is a surface of its own: here the running timer is handed to it, and the game again sees nothing to do.
    /// A preset with its own magma time gets a copy of the game's kill modifier with that duration; surfaces keep
    /// listing the game's, so ignoring one (the game's card, test drive immunity) still works.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController))]
    internal static class MagmaCarryOverPatch
    {
        private static readonly AccessTools.FieldRef<CarModifier.CarModifierInstance, object> Applier =
            AccessTools.FieldRefAccess<CarModifier.CarModifierInstance, object>("applier");

        private static readonly Action<SphereCarController, Surface> SetSurface =
            AccessTools.MethodDelegate<Action<SphereCarController, Surface>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.CurrentSurface)));

        private static readonly AccessTools.FieldRef<CarModifier.CarModifierInstance, CarModifier> Reference =
            AccessTools.FieldRefAccess<CarModifier.CarModifierInstance, CarModifier>("reference");

        private static readonly Dictionary<(CarModifier, float), CarModifier> Timed =
            new Dictionary<(CarModifier, float), CarModifier>();
        private static readonly Dictionary<CarModifier, CarModifier> Originals = new Dictionary<CarModifier, CarModifier>();

        private static CarModifier Original(CarModifier m) => Originals.TryGetValue(m, out var from) ? from : m;

        /// <summary><paramref name="original"/> as it runs on <paramref name="surface"/>.</summary>
        private static CarModifier On(Surface surface, CarModifier original)
        {
            if (!(SurfaceRegistry.PresetOf(surface)?.MagmaTime is float time)) return original;
            if (Timed.TryGetValue((original, time), out var copy) && copy) return copy;
            copy = UnityEngine.Object.Instantiate(original);
            copy.durationSeconds = time;
            Originals[copy] = original;
            return Timed[(original, time)] = copy;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(SphereCarController.RegisterModifier))]
        private static void UseMagmaTime(ref CarModifier.CarModifierInstance carModifier)
        {
            if (carModifier == null || !carModifier.reference.killOnEnd || !(carModifier.applier is Surface surface)) return;
            var timed = On(surface, carModifier.reference);
            if (timed != carModifier.reference) carModifier = new CarModifier.CarModifierInstance(timed, surface);
        }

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
            {
                if (m == null || !m.reference.killOnEnd || !ReferenceEquals(m.applier, previous)) continue;
                var original = Original(m.reference);
                if (Array.IndexOf(current.carModifiers, original) < 0 || current.carModifiersToIgnore.Contains(original)) continue;
                Applier(m) = current;
                var next = On(current, original);
                if (next == m.reference) continue;
                // Another magma time: never more left than before, nor than the new surface gives.
                Reference(m) = next;
                m.endTime = Math.Min(m.endTime, Time.time + next.durationSeconds);
            }
        }

        // Death and the finish clear the modifiers but not the surface, so the same magma would not start them again.
        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.Kill))]
        private static void Killed(SphereCarController __instance) => LeaveSurface(__instance);

        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.FinishRace))]
        private static void Finished(SphereCarController __instance) => LeaveSurface(__instance);
    }
}
