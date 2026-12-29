using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Format;
using Player;
using UnityEngine;
using World;
using UObject = UnityEngine.Object;

namespace MapMaker.Building
{
    /// <summary>
    /// The map's surface presets as real game surfaces: each one is a copy of its base, listed in
    /// <c>SurfaceManager.instance.surfaces</c> after the game's own. The game sends surfaces over the network as
    /// indexes into that list, so the game's stay first and the copies follow in preset order.
    /// </summary>
    internal static class SurfaceRegistry
    {
        private sealed class Entry
        {
            public Surface Copy;
            public Surface Base;
            public SurfacePreset Preset;
        }

        private static readonly string[] TintProperties = { "_Color", "_BaseColor" };

        private static List<Entry> _entries = new List<Entry>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>
        /// Makes the copies match <paramref name="presets"/>. A preset that keeps its name and base keeps its object,
        /// so new values apply at once to whatever already uses it. Changes nothing when it throws.
        /// True when a copy was created, replaced or removed, so pieces must be given their surface again.
        /// </summary>
        public static bool Sync(IReadOnlyList<SurfacePreset> presets)
        {
            if (presets == null || presets.Count == 0)
            {
                bool any = _entries.Count > 0;
                Clear();
                return any;
            }
            var sm = SurfaceManager.instance;
            if (!sm || sm.surfaces == null) throw new InvalidOperationException("the game's surface list is not loaded");

            var game = GameSurfaces();
            var wanted = new List<Entry>();
            for (int i = 0; i < presets.Count; i++)
            {
                var p = presets[i];
                if (MapBuilder.FindSurface(p.Name, game))
                {
                    LogOnce("name:" + p.Name, $"Surface preset '{p.Name}' skipped: the game already has a surface of that name");
                    continue;
                }
                var from = MapBuilder.FindSurface(p.Base, game);
                if (!from) throw new InvalidOperationException($"surfaces[{i}].base: unknown surface '{p.Base}'");
                wanted.Add(new Entry { Base = from, Preset = p });
            }

            var old = _entries;
            foreach (var e in wanted)
            {
                var same = old.Find(o => o.Copy && o.Base == e.Base && string.Equals(o.Preset.Name, e.Preset.Name, StringComparison.OrdinalIgnoreCase));
                e.Copy = same != null ? same.Copy : Copy(e.Base);
                Write(e, game);
            }
            _entries = wanted;
            sm.surfaces = game.Concat(wanted.Select(e => e.Copy)).ToArray();
            bool changed = wanted.Any(e => !old.Exists(o => ReferenceEquals(o.Copy, e.Copy)));
            foreach (var o in old)
            {
                if (IsCopy(o.Copy)) continue;
                Remove(o.Copy);
                changed = true;
            }
            return changed;
        }

        /// <summary>Takes the copies out of the game's list and destroys them.</summary>
        public static void Clear()
        {
            if (_entries.Count == 0) return;
            var sm = SurfaceManager.instance;
            if (sm && sm.surfaces != null) sm.surfaces = GameSurfaces().ToArray();
            var old = _entries;
            _entries = new List<Entry>();
            foreach (var e in old) Remove(e.Copy);
        }

        /// <summary>True when the current map has no presets in the game.</summary>
        public static bool IsEmpty => _entries.Count == 0;

        /// <summary>The preset <paramref name="s"/> was made from, or null for a game surface.</summary>
        public static SurfacePreset PresetOf(Surface s) => Find(s)?.Preset;

        /// <summary>The game surface <paramref name="s"/> is a copy of, or null when it is not a copy.</summary>
        public static Surface BaseOf(Surface s) => Find(s)?.Base;

        public static bool IsCopy(Surface s) => Find(s) != null;

        /// <summary>True when a map naming <paramref name="name"/> means one of the game's own surfaces.</summary>
        public static bool IsGameSurfaceName(string name) => MapBuilder.FindSurface(name, GameSurfaces());

        // By reference: a destroyed copy compares equal to null.
        private static Entry Find(Surface s)
        {
            if (s is null) return null;
            foreach (var e in _entries)
                if (ReferenceEquals(e.Copy, s)) return e;
            return null;
        }

        /// <summary>The game's own surfaces, without the copies; empty while none are loaded.</summary>
        public static List<Surface> GameSurfaces()
        {
            var sm = SurfaceManager.instance;
            return sm && sm.surfaces != null ? sm.surfaces.Where(s => !IsCopy(s)).ToList() : new List<Surface>();
        }

        private static Surface Copy(Surface from)
        {
            var copy = UObject.Instantiate(from); // also copies the effects block, but not the material in it
            if (from.effects?.material != null)
            {
                copy.effects.material = UObject.Instantiate(from.effects.material);
                copy.effects.material.name = from.effects.material.name; // IsSwappableMaterial goes by name
            }
            return copy;
        }

        private static void Write(Entry e, List<Surface> game)
        {
            var (s, from, p) = (e.Copy, e.Base, e.Preset);
            s.name = p.Name;
            SetModifiers(e, game);
            s.accelerationModifier = p.Acceleration ?? from.accelerationModifier;
            s.friction = p.Friction ?? from.friction;
            s.stickyness = p.Grip ?? from.stickyness;
            s.driftFriction = p.DriftFriction ?? from.driftFriction;

            var material = s.effects?.material;
            if (material == null || !ColorUtility.TryParseHtmlString(p.Tint, out var tint)) return;
            // Some materials (magma's) have no colour to set: the copy then gets another surface's material.
            if (!CanTint(material)) material = Borrow(s, game) ?? material;
            bool tinted = false;
            foreach (var property in TintProperties)
            {
                if (!material.HasProperty(property)) continue;
                tint.a = material.GetColor(property).a;
                material.SetColor(property, tint);
                tinted = true;
            }
            if (!tinted) LogOnce("tint:" + from.name, $"Surface '{from.name}' cannot be tinted: its material has no {string.Join(" or ", TintProperties)}");
        }

        private static bool CanTint(Material material) => TintProperties.Any(material.HasProperty);

        /// <summary>Gives the copy a tintable game material, asphalt's first; null when the game has none.</summary>
        private static Material Borrow(Surface copy, List<Surface> game)
        {
            var from = new[] { MapBuilder.FindSurface("Asphalt", game) }.Concat(game)
                .Select(g => g ? g.effects?.material : null)
                .FirstOrDefault(m => m != null && CanTint(m));
            if (from == null) return null;
            UObject.Destroy(copy.effects.material); // the copy's own, see Copy
            copy.effects.material = UObject.Instantiate(from);
            copy.effects.material.name = from.name; // IsSwappableMaterial goes by name
            return copy.effects.material;
        }

        // Magma is the game's own magma: its car modifiers (the kill timer and countdown), and the same set of the
        // ones switched off by an obstacle game modifier.
        private static void SetModifiers(Entry e, List<Surface> game)
        {
            var (s, from) = (e.Copy, e.Base);
            var magma = e.Preset.Magma ? MapBuilder.FindSurface("Magma", game) : null;
            if (e.Preset.Magma && !magma) LogOnce("magma", "Magma surface presets cannot kill: the game's Magma surface is not loaded");
            var modifiers = (magma ? magma : from).carModifiers ?? Array.Empty<CarModifier>();
            if ((s.carModifiers ?? Array.Empty<CarModifier>()).SequenceEqual(modifiers)) return;
            // A car on it leaves it now and takes the new ones at its next step on the ground.
            foreach (var car in UObject.FindObjectsOfType<SphereCarController>(true))
                if (car.CurrentSurface == s) Patches.MagmaCarryOverPatch.LeaveSurface(car);
            s.carModifiers = modifiers;
            s.carModifiersToIgnore = magma ? magma.carModifiersToIgnore : new HashSet<CarModifier>();
        }

        private static void Remove(Surface copy)
        {
            if (!copy) return;
            // The game takes a surface's car modifiers off when the car leaves it, but not once the surface is destroyed.
            if (copy.HasCarModifiers)
                foreach (var car in UObject.FindObjectsOfType<SphereCarController>(true)) car.UnregisterModifiers(copy);
            if (copy.effects?.material != null) UObject.Destroy(copy.effects.material);
            UObject.Destroy(copy);
        }

        private static void LogOnce(string key, string message)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(message);
        }
    }
}
