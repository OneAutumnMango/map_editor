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
            public SurfacePreset Preset; // null for the lava copy of a game surface
            public bool Lava;

            public bool Same(Entry o) => Base == o.Base && Lava == o.Lava &&
                string.Equals(Preset?.Name, o.Preset?.Name, StringComparison.OrdinalIgnoreCase);
        }

        private const string LavaTint = "#FF4020";

        private static readonly string[] TintProperties = { "_Color", "_BaseColor" };

        private static List<Entry> _entries = new List<Entry>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>
        /// Makes the copies match <paramref name="presets"/>. A preset that keeps its name and base keeps its object,
        /// so new values apply at once to whatever already uses it. Changes nothing when it throws.
        /// True when a copy was created, replaced or removed, so pieces must be given their surface again.
        /// With <paramref name="lava"/> every surface also gets a lava copy, after the presets' copies.
        /// </summary>
        public static bool Sync(IReadOnlyList<SurfacePreset> presets, bool lava)
        {
            presets = presets ?? Array.Empty<SurfacePreset>();
            if (presets.Count == 0 && !lava)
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

            if (lava)
                wanted.AddRange(game.Select(g => new Entry { Base = g, Lava = true })
                    .Concat(wanted.Select(w => new Entry { Base = w.Base, Preset = w.Preset, Lava = true })).ToList());

            var old = _entries;
            var kill = lava ? KillModifiers(game) : null;
            foreach (var e in wanted)
            {
                var same = old.Find(o => o.Copy && o.Same(e));
                e.Copy = same != null ? same.Copy : Copy(e.Base);
                Write(e);
                if (e.Lava) e.Copy.carModifiers = (e.Base.carModifiers ?? Array.Empty<CarModifier>()).Union(kill).ToArray();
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
        public static bool IsEmpty => _entries.All(e => e.Preset == null);

        /// <summary>The preset <paramref name="s"/> was made from, or null for a game surface.</summary>
        public static SurfacePreset PresetOf(Surface s) => Find(s)?.Preset;

        /// <summary>The game surface <paramref name="s"/> is a copy of, or null when it is not a copy.</summary>
        public static Surface BaseOf(Surface s) => Find(s)?.Base;

        public static bool IsCopy(Surface s) => Find(s) != null;

        /// <summary>The lava copy of a game surface or a preset's copy; <paramref name="s"/> itself when there is none.</summary>
        public static Surface LavaOf(Surface s)
        {
            var own = Find(s);
            if (own != null && own.Lava) return s;
            var lava = own == null
                ? _entries.Find(e => e.Lava && e.Preset == null && e.Base == s)
                : _entries.Find(e => e.Lava && e.Base == own.Base && ReferenceEquals(e.Preset, own.Preset));
            return lava != null ? lava.Copy : s;
        }

        // The game's own "too long on this" rule: magma's timed kill modifier, with its countdown.
        private static CarModifier[] KillModifiers(List<Surface> game)
        {
            CarModifier[] Of(Surface s) => s && s.carModifiers != null ? s.carModifiers.Where(m => m && m.killOnEnd).ToArray() : Array.Empty<CarModifier>();
            var kill = Of(MapBuilder.FindSurface("Magma", game));
            if (kill.Length == 0) kill = game.SelectMany(Of).Distinct().ToArray();
            if (kill.Length == 0) LogOnce("kill", "Lava pieces cannot kill: no game surface has a timed kill modifier");
            return kill;
        }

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

        private static void Write(Entry e)
        {
            var (s, from, p) = (e.Copy, e.Base, e.Preset);
            var sourceName = p?.Name ?? from.name;
            s.name = e.Lava ? sourceName + " (lava)" : sourceName;
            if (p == null) { Tint(e, LavaTint); return; }
            s.accelerationModifier = p.Acceleration ?? from.accelerationModifier;
            s.friction = p.Friction ?? from.friction;
            s.stickyness = p.Grip ?? from.stickyness;
            s.driftFriction = p.DriftFriction ?? from.driftFriction;
            s.bouncyness = p.Bounce ?? from.bouncyness;
            Tint(e, e.Lava ? LavaTint : p.Tint);
        }

        private static void Tint(Entry e, string colour)
        {
            var material = e.Copy.effects?.material;
            if (material == null || !ColorUtility.TryParseHtmlString(colour, out var tint)) return;
            bool tinted = false;
            foreach (var property in TintProperties)
            {
                if (!material.HasProperty(property)) continue;
                tint.a = material.GetColor(property).a;
                material.SetColor(property, tint);
                tinted = true;
            }
            if (!tinted) LogOnce("tint:" + e.Base.name, $"Surface '{e.Base.name}' cannot be tinted: its material has no {string.Join(" or ", TintProperties)}");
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
