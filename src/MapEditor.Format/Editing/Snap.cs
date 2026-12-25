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

    /// <summary>
    /// A piece as an oriented box: pivot <see cref="Pos"/>, map rotation <see cref="Rot"/>, and the box
    /// (<see cref="Min"/>..<see cref="Max"/>) relative to the pivot in the pose frame (native rotation and scale and
    /// the map scale applied, before <see cref="Rot"/>).
    /// </summary>
    public readonly struct PieceBox
    {
        public Vec3 Pos { get; }
        public Quat Rot { get; }
        public Vec3 Min { get; }
        public Vec3 Max { get; }

        public PieceBox(Vec3 pos, Quat rot, Vec3 min, Vec3 max)
        {
            Pos = pos;
            Rot = rot;
            Min = min;
            Max = max;
        }

        public Vec3 LocalCentre => new Vec3((Min.X + Max.X) / 2, (Min.Y + Max.Y) / 2, (Min.Z + Max.Z) / 2);
        public Vec3 WorldCentre => Pos + Rot * LocalCentre;
        public PieceBox At(Vec3 pos, Quat rot) => new PieceBox(pos, rot, Min, Max);
    }

    /// <summary>Result of <see cref="Snap.AnchorFlush"/>: the moving piece's new pose and the target face (for a preview).</summary>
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
        public const float AnchorDistance = 2f;
        /// <summary>How far (per axis, metres) the moving piece's centre may be from its snapped place for <see cref="AnchorFlush"/>.</summary>
        public const float AnchorReach = 4f;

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

        /// <summary>
        /// Flush end-to-end anchor snap (E8). For each target, in the target's own frame:
        /// <list type="number">
        /// <item>the moving piece's rotation relative to the target is rounded to the nearest of the 24 axis-aligned
        /// rotations (the heading lines up, as the game's anchor snap aligns rotations, MathUtils.GetAnchorAlignment);</item>
        /// <item>for each side face (the two target axes that are not the most vertical one in the world), the moving
        /// box is put against that face: touching along the face normal (no gap, no overlap), centred across it, and
        /// with its top level with the target's top (the road surface);</item>
        /// <item>a candidate counts when the moving centre is within <paramref name="reach"/> of it along the normal and
        /// vertically, and within the larger of <paramref name="reach"/> and half the face width across it.</item>
        /// </list>
        /// The nearest candidate wins. Works for any target rotation, scale and pivot (boxes are pivot-relative).
        /// </summary>
        public static AnchorFit? AnchorFlush(PieceBox moving, IReadOnlyList<PieceBox> targets, float reach = AnchorReach)
        {
            if (targets == null) return null;
            var mc = moving.WorldCentre;
            var mHalf = Half(moving.Min, moving.Max);
            AnchorFit? best = null;
            float bestSq = float.MaxValue;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                var t = targets[ti];
                var inv = t.Rot.Inverse();
                var rel = Quat.NearestCube(inv * moving.Rot);
                var h = Abs(rel * mHalf); // moving half extents along the target axes
                var c = inv * (mc - t.Pos);
                var tc = t.LocalCentre;
                var tHalf = Half(t.Min, t.Max);

                int v = 0;
                float vy = 0f;
                for (int i = 0; i < 3; i++)
                {
                    float y = (t.Rot * Axis(i, 1f)).Y;
                    if (Math.Abs(y) > Math.Abs(vy)) { vy = y; v = i; }
                }
                bool up = vy >= 0f; // +v points up in the world
                float nv = up ? Get(t.Max, v) - Get(h, v) : Get(t.Min, v) + Get(h, v);

                for (int a = 0; a < 3; a++)
                {
                    if (a == v) continue;
                    int b = 3 - a - v;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float na = s > 0 ? Get(t.Max, a) + Get(h, a) : Get(t.Min, a) - Get(h, a);
                        float nb = Get(tc, b);
                        float gap = Math.Abs(na - Get(c, a)), lat = Math.Abs(nb - Get(c, b)), vert = Math.Abs(nv - Get(c, v));
                        if (gap > reach || vert > reach || lat > Math.Max(reach, Get(tHalf, b))) continue;
                        float sq = gap * gap + lat * lat + vert * vert;
                        if (sq >= bestSq) continue;
                        bestSq = sq;
                        var n = Set(Set(Set(default, a, na), b, nb), v, nv);
                        var rot = t.Rot * rel;
                        var worldCentre = t.Pos + t.Rot * n;
                        var pos = worldCentre - rot * moving.LocalCentre;
                        var f = Set(Set(Set(default, a, s > 0 ? Get(t.Max, a) : Get(t.Min, a)), b, Get(tc, b)), v, Get(tc, v));
                        best = new AnchorFit(pos, rot, ti, t.Pos + t.Rot * f, t.Rot * Axis(a, s),
                            t.Rot * Axis(b, Get(tHalf, b)), t.Rot * Axis(v, Get(tHalf, v)), (float)Math.Sqrt(sq));
                    }
                }
            }
            return best;
        }

        private static Vec3 Half(Vec3 min, Vec3 max) => new Vec3((max.X - min.X) / 2, (max.Y - min.Y) / 2, (max.Z - min.Z) / 2);
        private static Vec3 Abs(Vec3 v) => new Vec3(Math.Abs(v.X), Math.Abs(v.Y), Math.Abs(v.Z));
        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);
        private static Vec3 Axis(int i, float len) => Set(default, i, len);

        // A non-positive step means snapping is off.
        private static float Step(float v, float step) =>
            step > 0f ? (float)(Math.Round(v / step, MidpointRounding.AwayFromZero) * step) : v;
    }
}
