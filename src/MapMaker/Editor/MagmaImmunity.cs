using System.Collections.Generic;
using MapMaker.Patches;
using Player;
using UnityEngine;
using World;

namespace MapMaker.Editor
{
    /// <summary>
    /// Test drive option: magma does not kill. Does what the game's card does
    /// (ObstacleGameModifierIgnoreSurfaceCarModifier): lists the kill modifiers as ignored on their surfaces.
    /// </summary>
    internal static class MagmaImmunity
    {
        // What this added, so turning it off leaves the game's own entries.
        private static readonly List<(HashSet<CarModifier> Set, CarModifier Modifier)> Added =
            new List<(HashSet<CarModifier>, CarModifier)>();
        private static bool _on;

        /// <summary>Every frame: the game clears the lists between rounds, and presets add surfaces.</summary>
        public static void Sync(bool on)
        {
            if (on) Add();
            if (on == _on) return;
            _on = on;
            if (!on)
            {
                foreach (var (set, modifier) in Added) set.Remove(modifier);
                Added.Clear();
            }
            // Off the surface and back at the next step on the ground: its timer is dropped, or starts again.
            foreach (var car in Object.FindObjectsOfType<SphereCarController>(true))
            {
                var s = car.CurrentSurface;
                if (s && s.HasCarModifiers) MagmaCarryOverPatch.LeaveSurface(car);
            }
        }

        private static void Add()
        {
            var sm = SurfaceManager.instance;
            if (!sm || sm.surfaces == null) return;
            foreach (var surface in sm.surfaces)
            {
                if (!surface || surface.carModifiers == null) continue;
                foreach (var modifier in surface.carModifiers)
                    if (modifier && modifier.killOnEnd && surface.carModifiersToIgnore.Add(modifier))
                        Added.Add((surface.carModifiersToIgnore, modifier));
            }
        }
    }
}
