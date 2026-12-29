using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Player;
using World;

namespace MapMaker.Patches
{
    /// <summary>
    /// The game drops a surface's kill timer when the car leaves it and starts a new one on the next surface. Between
    /// two magma surfaces (the game's and a preset's) the countdown carries on instead.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController), "SurfaceChange")]
    internal static class MagmaCarryOverPatch
    {
        private static void Prefix(Surface previous, List<CarModifier.CarModifierInstance> ____modifierStack,
            out List<CarModifier.CarModifierInstance> __state) =>
            __state = ____modifierStack.Where(m => m != null && m.reference.killOnEnd && ReferenceEquals(m.applier, previous)).ToList();

        private static void Postfix(Surface current, List<CarModifier.CarModifierInstance> ____modifierStack,
            List<CarModifier.CarModifierInstance> __state)
        {
            if (__state == null) return;
            foreach (var old in __state)
                foreach (var now in ____modifierStack)
                    if (now != null && now.reference == old.reference && ReferenceEquals(now.applier, current))
                    {
                        now.startTime = old.startTime;
                        now.endTime = old.endTime;
                    }
        }
    }
}
