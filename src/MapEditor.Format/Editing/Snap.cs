using System;
using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    public readonly struct Vec3 : IEquatable<Vec3>
    {
        public float X { get; }
        public float Y { get; }
        public float Z { get; }

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public bool Equals(Vec3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is Vec3 o && Equals(o);
        public override int GetHashCode() => (X, Y, Z).GetHashCode();
        public override string ToString() => "(" + X + ", " + Y + ", " + Z + ")";
    }

    /// <summary>World-space axis-aligned box.</summary>
    public readonly struct Bounds3
    {
        public Vec3 Min { get; }
        public Vec3 Max { get; }

        public Bounds3(Vec3 min, Vec3 max)
        {
            Min = min;
            Max = max;
        }

        public static Bounds3 FromCenterSize(Vec3 c, Vec3 size)
        {
            var half = new Vec3(size.X / 2, size.Y / 2, size.Z / 2);
            return new Bounds3(c - half, c + half);
        }

        // Ordered -X, +X, -Y, +Y, -Z, +Z, so face i is opposite face i ^ 1.
        internal Vec3[] FaceCentres()
        {
            float x = (Min.X + Max.X) / 2, y = (Min.Y + Max.Y) / 2, z = (Min.Z + Max.Z) / 2;
            return new[]
            {
                new Vec3(Min.X, y, z), new Vec3(Max.X, y, z),
                new Vec3(x, Min.Y, z), new Vec3(x, Max.Y, z),
                new Vec3(x, y, Min.Z), new Vec3(x, y, Max.Z),
            };
        }
    }

    public static class Snap
    {
        public const float AnchorDistance = 2f;

        public static Vec3 Grid(Vec3 p, float size) => new Vec3(Step(p.X, size), Step(p.Y, size), Step(p.Z, size));

        /// <summary>Degrees rounded to a multiple of <paramref name="step"/>; not wrapped to 0-360.</summary>
        public static float Angle(float deg, float step) => Step(deg, step);

        /// <summary>
        /// The translation that puts a face centre of <paramref name="moving"/> onto the nearest opposite face
        /// centre of <paramref name="neighbours"/> (+X to -X and so on), or null if none is within <paramref name="maxDistance"/>. The neighbours
        /// must not include the moving piece.
        /// </summary>
        public static Vec3? Anchor(IEnumerable<Bounds3> moving, IEnumerable<Bounds3> neighbours, float maxDistance = AnchorDistance)
        {
            var own = new List<Vec3[]>();
            foreach (var b in moving) own.Add(b.FaceCentres());

            Vec3? best = null;
            float bestSq = maxDistance * maxDistance;
            foreach (var n in neighbours)
            {
                var targets = n.FaceCentres();
                foreach (var sources in own)
                    for (int face = 0; face < targets.Length; face++)
                    {
                        var d = targets[face ^ 1] - sources[face];
                        float sq = d.X * d.X + d.Y * d.Y + d.Z * d.Z;
                        if (sq > bestSq) continue;
                        bestSq = sq;
                        best = d;
                    }
            }
            return best;
        }

        // A non-positive step means snapping is off.
        private static float Step(float v, float step) =>
            step > 0f ? (float)(Math.Round(v / step, MidpointRounding.AwayFromZero) * step) : v;
    }
}
