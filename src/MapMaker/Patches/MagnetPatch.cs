using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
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
            /// <summary>The ray that found <see cref="Surface"/>.</summary>
            public Vector3 Direction;
            public float Length;
            /// <summary>Null when the car has none, then nothing pulls it.</summary>
            public GravityShapeRigidbody Body;
            /// <summary>Strength at the last tick, 0 when not stuck.</summary>
            public float LastStrength;

            public bool Touching => State.Active && !(Surface is null);
        }

        private static readonly ConditionalWeakTable<SphereCarController, Car> Cars =
            new ConditionalWeakTable<SphereCarController, Car>();
        private static readonly ConditionalWeakTable<GravityShapeRigidbody, Car> Bodies =
            new ConditionalWeakTable<GravityShapeRigidbody, Car>();

        internal static readonly Action<SphereCarController, Vector3> SetFloorNormal =
            AccessTools.MethodDelegate<Action<SphereCarController, Vector3>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.FloorNormal)));
        private static readonly Action<SphereCarController, Surface> SetCurrentSurface =
            AccessTools.MethodDelegate<Action<SphereCarController, Surface>>(
                AccessTools.PropertySetter(typeof(SphereCarController), nameof(SphereCarController.CurrentSurface)));

        private static readonly AccessTools.FieldRef<GravityShapeRigidbody, float> FloatTimer =
            AccessTools.FieldRefAccess<GravityShapeRigidbody, float>("_floatTimer");

        /// <summary>True when the game's first ground ray goes through <see cref="GroundDirection"/>.</summary>
        private static bool _redirected;

        /// <summary>
        /// The game looks for ground straight down first, 1 m far. On a magnet it must repeat the ray that found the
        /// magnet instead: otherwise a floor at the foot of a wall wins, and a car held farther out counts as airborne
        /// and cannot jump off.
        /// </summary>
        [HarmonyTranspiler, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static IEnumerable<CodeInstruction> RedirectGroundRay(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var down = AccessTools.PropertyGetter(typeof(Vector3), nameof(Vector3.down));
            var calls = code.Where(c => c.Calls(down)).ToList();
            _redirected = calls.Count == 1;
            if (!_redirected)
            {
                Plugin.Log.LogError($"Magnet surfaces: expected 1 downward ray in the car's Simulate, found {calls.Count}. Driving on walls will be unreliable");
                return code;
            }
            int i = code.IndexOf(calls[0]);
            // The first of the two takes over the labels of the call.
            code[i] = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(calls[0]).MoveBlocksFrom(calls[0]);
            code.Insert(i + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MagnetPatch), nameof(GroundDirection))));
            return code;
        }

        private static Vector3 GroundDirection(SphereCarController controller) =>
            Cars.TryGetValue(controller, out var car) && car.Touching ? car.Direction : Vector3.down;

        /// <param name="__state">The game's ray length when it was replaced for this tick.</param>
        [HarmonyPrefix, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void BeforeSimulate(SphereCarController __instance, float delta, out float? __state)
        {
            __state = null;
            if (!Cars.TryGetValue(__instance, out var car))
            {
                car = new Car();
                Cars.Add(__instance, car);
                car.Body = __instance.sphereGravityShapeRigidbody
                    ? __instance.sphereGravityShapeRigidbody
                    : __instance.sphereRigidbody.GetComponent<GravityShapeRigidbody>();
                if (car.Body) Bodies.Add(car.Body, car);
                else Plugin.Log.LogWarning("Magnet surfaces will not pull this car: it has no gravity body");
            }

            var position = __instance.sphereRigidbody.position;
            if (car.LastPosition is Vector3 last && (position - last).sqrMagnitude > TeleportDistance * TeleportDistance)
                car.State.Reset();
            car.LastPosition = position;

            Vector3? normal = null;
            Surface surface = null;
            if (car.State.Active || !SurfaceRegistry.IsEmpty)
                normal = FindContact(__instance, car, position, out surface);
            var preset = SurfaceRegistry.PresetOf(surface);
            car.State.Step(normal is Vector3 n ? new Vec3(n.x, n.y, n.z) : (Vec3?)null, preset, delta);

            bool magnet = IsMagnet(preset);
            car.Surface = magnet ? surface : null;
            if (magnet) car.Grab = preset.MagnetGrab;

            // A parked car's gravity is asleep: a new strength (tuning, or letting go) must wake it.
            if (car.State.Strength != car.LastStrength)
            {
                car.LastStrength = car.State.Strength;
                if (car.Body) FloatTimer(car.Body) = 0;
                // Any force wakes the body; the game's build has no Rigidbody.WakeUp.
                __instance.sphereRigidbody.AddForce(Vector3.down * 0.01f, ForceMode.Acceleration);
            }

            if (_redirected && car.Touching)
            {
                __state = __instance.floorRaycastDistance;
                __instance.floorRaycastDistance = car.Length;
            }
        }

        [HarmonyFinalizer, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void RestoreRayLength(SphereCarController __instance, float? __state)
        {
            if (__state.HasValue) __instance.floorRaycastDistance = __state.Value;
        }

        // Backstop for when the game's own ray still finds something else.
        [HarmonyPostfix, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Simulate))]
        private static void AfterSimulate(SphereCarController __instance)
        {
            if (!Cars.TryGetValue(__instance, out var car) || !car.Touching) return;
            SetFloorNormal(__instance, ToVector(car.State.Normal));
            SetCurrentSurface(__instance, car.Surface);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(SphereCarController), "PerformJump", typeof(Vector3), typeof(Vector3))]
        private static void AfterJump(SphereCarController __instance)
        {
            if (Cars.TryGetValue(__instance, out var car)) car.State.Jumped();
        }

        // Restart, respawn and rewind, also over a short distance.
        [HarmonyPostfix, HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Teleport))]
        private static void AfterTeleport(SphereCarController __instance)
        {
            if (Cars.TryGetValue(__instance, out var car)) car.State.Reset();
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
                bool magnet = IsMagnet(hitSurface);
                if (normal == null || magnet)
                {
                    normal = hit.normal;
                    found = hitSurface;
                    car.Direction = direction;
                    car.Length = length;
                }
                return magnet;
            }

            if (!(car.State.Active && Try(-ToVector(car.State.Normal), car.Grab))
                && !Try(-controller.car.up, controller.floorRaycastDistance))
                Try(Vector3.down, controller.floorRaycastDistance);
            surface = found;
            return normal;
        }

        internal static bool IsMagnet(Surface surface) => IsMagnet(SurfaceRegistry.PresetOf(surface));

        private static bool IsMagnet(SurfacePreset preset) => preset != null && preset.Magnet > 0;

        private static Vector3 ToVector(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
