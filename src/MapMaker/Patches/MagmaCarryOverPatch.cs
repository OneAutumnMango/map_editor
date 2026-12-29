using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Player;
using UnityEngine;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// The game drops a surface's kill timer when the car leaves it and starts a new one on the next surface. Here the
    /// countdown carries on when the car is back on magma at once: from one magma surface to another, also across the
    /// sliver of other surface at a seam.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController))]
    internal static class MagmaCarryOverPatch
    {
        private const float GraceSeconds = 0.25f;

        private sealed class Countdown { public float Start, End, LeftAt = float.NegativeInfinity; }

        private static readonly ConditionalWeakTable<SphereCarController, Countdown> Left =
            new ConditionalWeakTable<SphereCarController, Countdown>();

        private static readonly System.Action<SphereCarController, Surface> SetSurface =
            AccessTools.MethodDelegate<System.Action<SphereCarController, Surface>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.CurrentSurface)));

        /// <summary>Puts the car on the default surface, as the game does when it enables it, dropping the old one's
        /// modifiers.</summary>
        public static void LeaveSurface(SphereCarController car) => SetSurface(car, SurfaceManager.DefaultSurface);

        [HarmonyPrefix, HarmonyPatch("SurfaceChange")]
        private static void Leaving(SphereCarController __instance, Surface previous,
            List<CarModifier.CarModifierInstance> ____modifierStack)
        {
            foreach (var m in ____modifierStack)
                if (m != null && m.reference.killOnEnd && ReferenceEquals(m.applier, previous))
                {
                    var left = Left.GetOrCreateValue(__instance);
                    (left.Start, left.End, left.LeftAt) = (m.startTime, m.endTime, Time.time);
                }
        }

        [HarmonyPostfix, HarmonyPatch("SurfaceChange")]
        private static void Entered(SphereCarController __instance, Surface current,
            List<CarModifier.CarModifierInstance> ____modifierStack)
        {
            if (!Left.TryGetValue(__instance, out var left) || Time.time - left.LeftAt > GraceSeconds) return;
            foreach (var m in ____modifierStack)
                if (m != null && m.reference.killOnEnd && ReferenceEquals(m.applier, current))
                    (m.startTime, m.endTime) = (left.Start, left.End);
        }

        // Death and the finish clear the modifiers but not the surface, so the same magma would not start them again.
        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.Kill))]
        private static void Killed(SphereCarController __instance) => Cleared(__instance);

        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.FinishRace))]
        private static void Finished(SphereCarController __instance) => Cleared(__instance);

        private static void Cleared(SphereCarController car)
        {
            LeaveSurface(car);
            Left.Remove(car);
        }
    }
}
