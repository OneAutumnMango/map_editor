using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MapMaker.Building;
using MapMaker.Format;
using MapMaker.Format.Editing;
using Player;
using UnityEngine;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// Surface presets with a magnet: while the car touches one, its gravity points into that surface instead of down.
    /// <see cref="MagnetState"/> decides when it holds; this finds the contact and applies the pull.
    /// </summary>
    [HarmonyPatch]
    internal static class MagnetPatch
    {
        /// <summary>A longer move than this in one physics tick is a restart or respawn, not driving.</summary>
        private const float TeleportDistance = 5f;

        private sealed class Car
        {
            public readonly MagnetState State = new MagnetState();
            /// <summary>Reach of the surface the car is stuck to.</summary>
            public float Grab;
            public Vector3? LastPosition;
            /// <summary>The magnet surface touched this tick, null when none.</summary>
            public Surface Surface;
        }

        private static readonly ConditionalWeakTable<SphereCarController, Car> Cars =
            new ConditionalWeakTable<SphereCarController, Car>();
        private static readonly ConditionalWeakTable<GravityShapeRigidbody, Car> Bodies =
            new ConditionalWeakTable<GravityShapeRigidbody, Car>();

        private static readonly Action<SphereCarController, Vector3> SetFloorNormal =
            AccessTools.MethodDelegate<Action<SphereCarController, Vector3>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.FloorNormal)));
        private static readonly Action<SphereCarController, Surface> SetCurrentSurface =
            AccessTools.MethodDelegate<Action<SphereCarController, Surface>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.CurrentSurface)));

        [HarmonyPrefix, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void BeforeSimulate(SphereCarController __instance, float delta)
        {
            if (!Cars.TryGetValue(__instance, out var car))
            {
                car = new Car();
                Cars.Add(__instance, car);
                if (__instance.sphereGravityShapeRigidbody) Bodies.Add(__instance.sphereGravityShapeRigidbody, car);
                else Plugin.Log.LogWarning("Magnet surfaces will not pull this car: it has no gravity body");
            }

            var position = __instance.sphereRigidbody.position;
            if (car.LastPosition is Vector3 last && (position - last).sqrMagnitude > TeleportDistance * TeleportDistance)
                car.State.Reset();
            car.LastPosition = position;

            var normal = FindContact(__instance, car, position, out var surface);
            var preset = SurfaceRegistry.PresetOf(surface);
            car.State.Step(normal is Vector3 n ? new Vec3(n.x, n.y, n.z) : (Vec3?)null, preset, delta);

            bool magnet = IsMagnet(preset);
            car.Surface = magnet ? surface : null;
            if (magnet) car.Grab = preset.MagnetGrab;
        }

        // The game looks straight down first, so a floor below a magnet wall would win.
        [HarmonyPostfix, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void AfterSimulate(SphereCarController __instance)
        {
            if (!Cars.TryGetValue(__instance, out var car) || !car.State.Active || car.Surface is null) return;
            SetFloorNormal(__instance, ToVector(car.State.Normal));
            SetCurrentSurface(__instance, car.Surface);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(SphereCarController), "PerformJump", typeof(Vector3), typeof(Vector3))]
        private static void AfterJump(SphereCarController __instance)
        {
            if (Cars.TryGetValue(__instance, out var car)) car.State.Jumped();
        }

        // The game sets _gravity afresh before each call, so the strength does not build up.
        [HarmonyPrefix, HarmonyPatch(typeof(GravityShapeRigidbody), "ApplyGravity")]
        private static void BeforeGravity(GravityShapeRigidbody __instance, ref Vector3 ____gravity)
        {
            if (Bodies.TryGetValue(__instance, out var car) && car.State.Active)
                ____gravity = -ToVector(car.State.Normal) * (car.State.Strength * ____gravity.magnitude);
        }

        /// <summary>
        /// Normal and surface of what the car touches, null when nothing. A magnet wins over any other surface in
        /// reach: the other one would release the car at once.
        /// </summary>
        private static Vector3? FindContact(SphereCarController controller, Car car, Vector3 position, out Surface surface)
        {
            Vector3? normal = null;
            Surface found = null;

            // True when the search is over.
            bool Try(Vector3 direction, float length)
            {
                if (!Physics.Raycast(position, direction, out var hit, length, controller.floorLayerMask, QueryTriggerInteraction.Ignore))
                    return false;
                var hitSurface = hit.collider.TryGetComponent<SurfaceInfo>(out var info) ? info.surface : null;
                bool magnet = IsMagnet(SurfaceRegistry.PresetOf(hitSurface));
                if (normal == null || magnet)
                {
                    normal = hit.normal;
                    found = hitSurface;
                }
                return magnet;
            }

            if (!(car.State.Active && Try(-ToVector(car.State.Normal), car.Grab))
                && !Try(-controller.car.up, controller.floorRaycastDistance))
                Try(Vector3.down, controller.floorRaycastDistance);
            surface = found;
            return normal;
        }

        private static bool IsMagnet(SurfacePreset preset) => preset != null && preset.Magnet > 0;

        private static Vector3 ToVector(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
