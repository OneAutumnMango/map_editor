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
            Carry(__instance, current, ____modifierStack);
            Log(__instance, current, ____modifierStack);
        }

        private static void Carry(SphereCarController car, Surface current, List<CarModifier.CarModifierInstance> stack)
        {
            if (!Left.TryGetValue(car, out var left) || Time.time - left.LeftAt > GraceSeconds) return;
            foreach (var m in stack)
                if (m != null && m.reference.killOnEnd && ReferenceEquals(m.applier, current))
                    (m.startTime, m.endTime) = (left.Start, left.End);
        }

        // A car on magma without its timer gets it back, whatever lost it. Runs after the magnet has had its say on
        // the surface.
        [HarmonyPostfix, HarmonyPatch(nameof(SphereCarController.Simulate)), HarmonyPriority(Priority.Low)]
        private static void Restore(SphereCarController __instance, List<CarModifier.CarModifierInstance> ____modifierStack)
        {
            var surface = __instance.CurrentSurface;
            if (!surface || surface.carModifiers == null || !__instance.sphereCollider.enabled) return;
            foreach (var modifier in surface.carModifiers)
            {
                if (!modifier || !modifier.killOnEnd || surface.carModifiersToIgnore.Contains(modifier)) continue;
                if (____modifierStack.Exists(m => m != null && m.reference == modifier)) continue;
                __instance.RegisterModifier(modifier.GetInstance(surface));
                Carry(__instance, surface, ____modifierStack);
                Plugin.Log.LogWarning($"[Magma] the timer was missing on '{surface.name}': added again");
            }
        }

        // To find out what a failing transition does; capped so a flickering seam cannot fill the log.
        private static int _logged;

        private static void Log(SphereCarController car, Surface current, List<CarModifier.CarModifierInstance> stack)
        {
            var previous = Left.TryGetValue(car, out var left) && Time.time - left.LeftAt <= GraceSeconds;
            var timer = stack.Find(m => m != null && m.reference.killOnEnd);
            if ((!previous && timer == null) || _logged >= 300) return;
            _logged++;
            Plugin.Log.LogInfo($"[Magma] onto '{(current ? current.name : "nothing")}': " +
                               (timer == null ? "no timer" : $"{timer.endTime - Time.time:0.00} s left"));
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
