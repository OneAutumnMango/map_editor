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

    /// <summary>Result of <see cref="FaceSnap.Join(Vec3, Quat, IReadOnlyList{FacePatch}, IReadOnlyList{FacedPiece}, float)"/>: the moving piece's new pose and the target face (for a preview).</summary>
    public readonly struct AnchorFit
    {
        public Vec3 Pos { get; }
        public Quat Rot { get; }
        public int Target { get; }
        public Vec3 FaceCentre { get; }
        public Vec3 FaceNormal { get; }
        /// <summary>Half extents of the target face along its two in-plane axes (world vectors).</summary>
        public Vec3 FaceU { get; }
        public Vec3 FaceV { get; }
        public float Distance { get; }

        public AnchorFit(Vec3 pos, Quat rot, int target, Vec3 faceCentre, Vec3 faceNormal, Vec3 faceU, Vec3 faceV, float distance)
        {
            Pos = pos;
            Rot = rot;
            Target = target;
            FaceCentre = faceCentre;
            FaceNormal = faceNormal;
            FaceU = faceU;
            FaceV = faceV;
            Distance = distance;
        }
    }

    public static class Snap
    {
        public static Vec3 Grid(Vec3 p, float size) => new Vec3(Step(p.X, size), Step(p.Y, size), Step(p.Z, size));

        /// <summary>Degrees rounded to a multiple of <paramref name="step"/>; not wrapped to 0-360.</summary>
        public static float Angle(float deg, float step) => Step(deg, step);

        // A non-positive step means snapping is off.
        private static float Step(float v, float step) =>
            step > 0f ? (float)(Math.Round(v / step, MidpointRounding.AwayFromZero) * step) : v;
    }
}
