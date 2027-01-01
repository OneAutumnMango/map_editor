using System.Linq;

namespace MapMaker.Format
{
    /// <summary>A map's own road surface: a game surface (<see cref="Base"/>) with some values replaced.</summary>
    public class SurfacePreset
    {
        public const int MaxPerMap = 32;
        public const int MaxNameLength = 32;
        public const int MaxBaseLength = 64;
        public const float MinMagmaTime = 0.5f, MaxMagmaTime = 30f;

        public string Name { get; set; }
        /// <summary>Game surface this one starts from.</summary>
        public string Base { get; set; }
        /// <summary><c>#RRGGBB</c>.</summary>
        public string Tint { get; set; }

        // Null means the base surface's value.
        public float? Acceleration { get; set; }
        public float? Friction { get; set; }
        public float? Grip { get; set; }
        public float? DriftFriction { get; set; }

        public float Magnet { get; set; }
        public float MagnetGrab { get; set; } = 1.5f;
        public float MagnetRelease { get; set; } = 0.25f;

        /// <summary>How hard the road brakes a fast car, 0 (off) to 3; see <see cref="Format.Slowdown"/>.</summary>
        public float Slowdown { get; set; }
        public bool ShouldSerializeSlowdown() => Slowdown != 0;

        /// <summary>Kills like the game's magma, with its timer and countdown.</summary>
        public bool Magma { get; set; }
        public bool ShouldSerializeMagma() => Magma;
        /// <summary>Seconds on magma before it kills; null means the game's.</summary>
        public float? MagmaTime { get; set; }

        /// <summary>Traps cannot change a road with this surface.</summary>
        public bool Locked { get; set; }
        public bool ShouldSerializeLocked() => Locked;

        // The layout hash copies Base once per piece, so it must stay short.
        internal static bool IsBaseTooLongOrControl(string value) =>
            value != null && (value.Length > MaxBaseLength || value.Any(char.IsControl));

        public SurfacePreset Clone() => (SurfacePreset)MemberwiseClone();

        public static SurfacePreset BuiltInMagnet() =>
            new SurfacePreset { Name = "Magnet", Base = "Asphalt", Tint = "#B040FF", Magnet = 1.5f, Locked = true };

        public static SurfacePreset BuiltInPenalty() =>
            new SurfacePreset { Name = "Penalty", Base = "Asphalt", Tint = "#40E070", Slowdown = 1f };

        /// <summary>The surfaces every map can use without making them; fresh copies.</summary>
        public static SurfacePreset[] BuiltIns() => new[] { BuiltInMagnet(), BuiltInPenalty() };

        /// <summary>The built-in called <paramref name="name"/>, or null.</summary>
        public static SurfacePreset BuiltIn(string name) =>
            BuiltIns().FirstOrDefault(p => string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase));
    }
}
