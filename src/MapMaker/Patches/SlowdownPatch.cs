using System.Runtime.CompilerServices;
using HarmonyLib;
using MapMaker.Building;
using MapMaker.Format;
using Player;
using UnityEngine;

namespace MapMaker.Patches
{
    /// <summary>Surface presets with a slowdown brake a fast car that drives on them; see <see cref="Slowdown"/>.</summary>
    [HarmonyPatch]
    internal static class SlowdownPatch
    {
        private sealed class Car
        {
            /// <summary>Speed left on the last tick on a slowdown surface, null when it was not on one.</summary>
            public float? Speed;
        }

        private static readonly ConditionalWeakTable<SphereCarController, Car> Cars =
            new ConditionalWeakTable<SphereCarController, Car>();

        // After the magnet's postfix, which can set the current surface.
        [HarmonyPostfix, HarmonyPriority(Priority.Low), HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void AfterSimulate(SphereCarController __instance, float delta)
        {
            var car = Cars.GetOrCreateValue(__instance);
            var body = __instance.sphereRigidbody;
            if (!__instance.OnGround || body.isKinematic ||
                !(SurfaceRegistry.PresetOf(__instance.CurrentSurface) is { Slowdown: > 0 } preset))
            {
                car.Speed = null;
                return;
            }

            // Only the speed along the road: falling and jumping stay as they are.
            var along = Vector3.ProjectOnPlane(body.velocity, __instance.FloorNormal);
            float speed = along.magnitude;
            float slowed = Slowdown.Apply(car.Speed ?? speed, speed, __instance.maxSpeed, preset.Slowdown, delta);
            if (slowed < speed) body.velocity -= along * (1f - slowed / speed);
            car.Speed = slowed;
        }
    }
}
