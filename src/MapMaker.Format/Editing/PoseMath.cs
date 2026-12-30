using System;
using System.Collections.Generic;

namespace MapMaker.Format.Editing
{
    /// <summary>
    /// Unit quaternion with Unity's conventions (x, y, z, w; <c>a * b</c> applies b first, then a; left-handed,
    /// so a positive yaw turns +Z towards +X).
    /// </summary>
    public readonly struct Quat
    {
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float W { get; }

        public Quat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static Quat Identity => new Quat(0f, 0f, 0f, 1f);

        /// <summary>Rotation of <paramref name="degrees"/> about <paramref name="axis"/> (normalized here).</summary>
        public static Quat AngleAxis(float degrees, Vec3 axis)
        {
            double len = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
            if (len < 1e-9) return Identity;
            double half = degrees * Math.PI / 360.0;
            double s = Math.Sin(half) / len;
            return new Quat((float)(axis.X * s), (float)(axis.Y * s), (float)(axis.Z * s), (float)Math.Cos(half));
        }

        public Quat Inverse()
        {
            float n = X * X + Y * Y + Z * Z + W * W;
            if (n <= 0f) return Identity;
            return new Quat(-X / n, -Y / n, -Z / n, W / n);
        }

        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y + a.Y * b.W + a.Z * b.X - a.X * b.Z,
            a.W * b.Z + a.Z * b.W + a.X * b.Y - a.Y * b.X,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Rotates <paramref name="v"/> (as Unity's <c>Quaternion * Vector3</c>).</summary>
        public static Vec3 operator *(Quat q, Vec3 v)
        {
            // v' = v + 2w (u x v) + 2 u x (u x v), u = (x, y, z)
            float cx = q.Y * v.Z - q.Z * v.Y, cy = q.Z * v.X - q.X * v.Z, cz = q.X * v.Y - q.Y * v.X;
            float ccx = q.Y * cz - q.Z * cy, ccy = q.Z * cx - q.X * cz, ccz = q.X * cy - q.Y * cx;
            return new Vec3(v.X + 2f * (q.W * cx + ccx), v.Y + 2f * (q.W * cy + ccy), v.Z + 2f * (q.W * cz + ccz));
        }

        /// <summary>As Unity's <c>Quaternion.LookRotation</c>: +Z to <paramref name="forward"/>, +Y as close to <paramref name="up"/> as possible.</summary>
        public static Quat LookRotation(Vec3 forward, Vec3 up)
        {
            var z = V3.Norm(forward);
            var x = V3.Cross(up, z);
            if (V3.Len(x) < 1e-6f) x = V3.Cross(Math.Abs(z.Y) < 0.9f ? new Vec3(0, 1, 0) : new Vec3(1, 0, 0), z);
            x = V3.Norm(x);
            var y = V3.Cross(z, x);
            // Rotation matrix columns x, y, z -> quaternion.
            float m00 = x.X, m01 = y.X, m02 = z.X, m10 = x.Y, m11 = y.Y, m12 = z.Y, m20 = x.Z, m21 = y.Z, m22 = z.Z;
            float tr = m00 + m11 + m22;
            double qw, qx, qy, qz;
            if (tr > 0f)
            {
                double s = Math.Sqrt(tr + 1.0) * 2.0;
                qw = 0.25 * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                qw = (m21 - m12) / s; qx = 0.25 * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25 * s; qz = (m12 + m21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25 * s;
            }
            return new Quat((float)qx, (float)qy, (float)qz, (float)qw);
        }

        /// <summary>As Unity's <c>Quaternion.FromToRotation</c>: the shortest rotation taking direction <paramref name="from"/> to <paramref name="to"/>.</summary>
        public static Quat FromTo(Vec3 from, Vec3 to)
        {
            var a = V3.Norm(from);
            var b = V3.Norm(to);
            float d = V3.Dot(a, b);
            if (d > 0.999999f) return Identity;
            if (d < -0.999999f)
            {
                var perp = V3.Cross(Math.Abs(a.X) < 0.9f ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0), a);
                return AngleAxis(180f, perp);
            }
            float deg = (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, d))) * 180.0 / Math.PI);
            return AngleAxis(deg, V3.Cross(a, b));
        }

        public static float Dot(Quat a, Quat b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

        /// <summary>Angle in degrees between two rotations (0..180), as Unity's <c>Quaternion.Angle</c>.</summary>
        public static float Angle(Quat a, Quat b)
        {
            double d = Math.Min(Math.Abs(Dot(a, b)), 1.0);
            return (float)(2.0 * Math.Acos(d) * 180.0 / Math.PI);
        }

        /// <summary>
        /// As <see cref="Angle"/>, but accurate for tiny turns: acos of the dot product (and Unity's
        /// <c>Quaternion.Angle</c>) reads 0 below about 0.16 degrees. Neither rotation need be normalized.
        /// </summary>
        public static float PreciseAngle(Quat a, Quat b)
        {
            var d = new Quat(-a.X, -a.Y, -a.Z, a.W) * b;
            double v = Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
            return (float)(2.0 * Math.Atan2(v, Math.Abs((double)d.W)) * 180.0 / Math.PI);
        }

        /// <summary>The 24 rotations that map the axes onto the axes (each listed at least once).</summary>
        public static readonly Quat[] CubeRotations = BuildCube();

        private static Quat[] BuildCube()
        {
            var list = new System.Collections.Generic.List<Quat>();
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    for (int z = 0; z < 4; z++)
                    {
                        var q = AngleAxis(90f * y, new Vec3(0, 1, 0)) * AngleAxis(90f * x, new Vec3(1, 0, 0)) * AngleAxis(90f * z, new Vec3(0, 0, 1));
                        bool dup = false;
                        foreach (var o in list) if (Math.Abs(Dot(o, q)) > 0.999f) { dup = true; break; }
                        if (!dup) list.Add(q);
                    }
            return list.ToArray();
        }

        /// <summary>The cube rotation nearest to <paramref name="q"/>.</summary>
        public static Quat NearestCube(Quat q)
        {
            Quat best = Identity;
            float bestDot = -1f;
            foreach (var c in CubeRotations)
            {
                float d = Math.Abs(Dot(c, q));
                if (d > bestDot) { bestDot = d; best = c; }
            }
            return best;
        }

        public override string ToString() => "(" + X + ", " + Y + ", " + Z + ", " + W + ")";
    }

    /// <summary>
    /// Centre-pivot rotation of a piece pose (E7). A stored pose is the piece's pivot (<c>pos</c>, <c>rot</c>); the
    /// live object is built with <c>rotation = rot * nativeRotation</c> and <c>localScale = scale ⊙ nativeScale</c>
    /// (LiveScene / MapBuilder). The catalog bounds are relative to the pivot with the native rotation and scale
    /// applied, so the visual centre in the pose frame is <see cref="LocalCentre"/>. Rotating about that centre
    /// changes <c>pos</c> so the centre stays where it is; the stored format does not change.
    /// </summary>
    public static class PoseMath
    {
        /// <summary>Smallest and largest scale magnitude the editor's scale tool allows (the validator only refuses 0).</summary>
        public const float MinScale = 0.05f, MaxScale = 100f;

        public static Vec3 Scale(Vec3 a, Vec3 b) => new Vec3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

        /// <summary>Clamps the magnitude to [<see cref="MinScale"/>, <see cref="MaxScale"/>], keeping the sign (0 becomes +MinScale).</summary>
        public static float ClampScale(float s)
        {
            if (float.IsNaN(s)) return 1f;
            float sign = s < 0f ? -1f : 1f;
            float m = Math.Abs(s);
            return sign * Math.Max(MinScale, Math.Min(MaxScale, m));
        }

        /// <summary>Rounds to a multiple of <paramref name="step"/> (sign kept, never 0), then clamps.</summary>
        public static float SnapScale(float s, float step)
        {
            if (step <= 0f) return ClampScale(s);
            float sign = s < 0f ? -1f : 1f;
            float m = (float)(Math.Round(Math.Abs(s) / step, MidpointRounding.AwayFromZero) * step);
            if (m < step) m = step;
            return ClampScale(sign * m);
        }

        /// <summary>
        /// Scales one piece of a group, keeping the group one structure: its visual centre's offset from
        /// <paramref name="pivot"/> and its own size grow by <paramref name="factor"/>, along the world
        /// <paramref name="direction"/> only (the piece's local axis nearest it takes the factor) or, when null, in all
        /// directions. A piece scaled alone about its own centre stays put.
        /// </summary>
        public static (Vec3 pos, Vec3 scale) ScaleInGroup(Vec3 pos, Quat rot, Vec3 boundsCentre, Quat nativeRotation,
            Vec3 scale, Vec3 pivot, Vec3? direction, float factor)
        {
            var newScale = new Vec3(scale.X * factor, scale.Y * factor, scale.Z * factor);
            var offset = pos + rot * LocalCentre(boundsCentre, nativeRotation, scale) - pivot;
            if (direction is Vec3 d)
            {
                int axis = NearestAxis(rot * nativeRotation, d);
                newScale = new Vec3(axis == 0 ? newScale.X : scale.X, axis == 1 ? newScale.Y : scale.Y, axis == 2 ? newScale.Z : scale.Z);
                float along = (offset.X * d.X + offset.Y * d.Y + offset.Z * d.Z) * (factor - 1f);
                offset = offset + new Vec3(d.X * along, d.Y * along, d.Z * along);
            }
            else offset = new Vec3(offset.X * factor, offset.Y * factor, offset.Z * factor);
            return (pivot + offset - rot * LocalCentre(boundsCentre, nativeRotation, newScale), newScale);
        }

        /// <summary>The local axis (0, 1, 2) of <paramref name="rotation"/> nearest the world line along <paramref name="direction"/>.</summary>
        public static int NearestAxis(Quat rotation, Vec3 direction)
        {
            int best = 0;
            float bestDot = -1f;
            for (int i = 0; i < 3; i++)
            {
                var a = rotation * new Vec3(i == 0 ? 1 : 0, i == 1 ? 1 : 0, i == 2 ? 1 : 0);
                float dot = Math.Abs(a.X * direction.X + a.Y * direction.Y + a.Z * direction.Z);
                if (dot > bestDot + 1e-5f) { best = i; bestDot = dot; }
            }
            return best;
        }

        /// <summary>
        /// <paramref name="factor"/> held back so no listed scale component leaves [<see cref="MinScale"/>,
        /// <see cref="MaxScale"/>] (one already outside may stay, not move further). A group is limited as a whole.
        /// </summary>
        public static float LimitFactor(float factor, IEnumerable<float> components)
        {
            float lo = 0f, hi = float.MaxValue;
            foreach (var c in components)
            {
                float m = Math.Abs(c);
                if (m <= 0f) continue;
                lo = Math.Max(lo, Math.Min(1f, MinScale / m));
                hi = Math.Min(hi, Math.Max(1f, MaxScale / m));
            }
            return Math.Max(lo, Math.Min(hi, factor));
        }

        /// <summary>
        /// The pivot position after changing the map scale from <paramref name="oldScale"/> to
        /// <paramref name="newScale"/> with the visual centre fixed (<paramref name="boundsCentre"/>: the centre at
        /// scale 1 in the pose frame, as for <see cref="LocalCentre"/>).
        /// </summary>
        public static Vec3 ScaleAbout(Vec3 pos, Quat rot, Vec3 boundsCentre, Quat nativeRotation, Vec3 oldScale, Vec3 newScale)
        {
            var before = LocalCentre(boundsCentre, nativeRotation, oldScale);
            var after = LocalCentre(boundsCentre, nativeRotation, newScale);
            return pos + rot * (before - after);
        }

        /// <summary>
        /// The piece's visual centre relative to its pivot, in the pose frame (before <c>rot</c>): the catalog
        /// bounds centre <paramref name="boundsCentre"/> with the map <paramref name="scale"/> applied in the native
        /// frame (as the object's localScale does).
        /// </summary>
        public static Vec3 LocalCentre(Vec3 boundsCentre, Quat nativeRotation, Vec3 scale)
        {
            if (scale.X == 1f && scale.Y == 1f && scale.Z == 1f) return boundsCentre;
            return nativeRotation * Scale(scale, nativeRotation.Inverse() * boundsCentre);
        }

        /// <summary>World position of the centre for a pose.</summary>
        public static Vec3 WorldCentre(Vec3 pos, Quat rot, Vec3 localCentre) => pos + rot * localCentre;

        /// <summary>The pivot position that puts the centre at <paramref name="worldCentre"/> with rotation <paramref name="rot"/>.</summary>
        public static Vec3 PositionFor(Vec3 worldCentre, Quat rot, Vec3 localCentre) => worldCentre - rot * localCentre;

        /// <summary>The pivot position after changing the rotation from <paramref name="rot"/> to <paramref name="newRot"/> with the centre fixed.</summary>
        public static Vec3 WithRotation(Vec3 pos, Quat rot, Vec3 localCentre, Quat newRot) =>
            PositionFor(WorldCentre(pos, rot, localCentre), newRot, localCentre);

        /// <summary>Applies the world rotation <paramref name="delta"/> (<c>newRot = delta * rot</c>) about the centre.</summary>
        public static (Vec3 pos, Quat rot) RotateAbout(Vec3 pos, Quat rot, Vec3 localCentre, Quat delta)
        {
            var newRot = delta * rot;
            return (WithRotation(pos, rot, localCentre, newRot), newRot);
        }

        /// <summary><see cref="RotateAbout(Vec3, Quat, Vec3, Quat)"/> with the centre from the catalog bounds, native rotation and map scale.</summary>
        public static (Vec3 pos, Quat rot) RotateAbout(Vec3 pos, Quat rot, Vec3 boundsCentre, Quat nativeRotation, Vec3 scale, Quat delta) =>
            RotateAbout(pos, rot, LocalCentre(boundsCentre, nativeRotation, scale), delta);
    }

    /// <summary>Mirroring and group turning of poses. Centres and pivots are the caller's.</summary>
    public static class PoseOps
    {
        /// <summary>A copy of <paramref name="scale"/> with component <paramref name="axis"/> (0, 1, 2) negated.</summary>
        public static float[] MirrorScale(float[] scale, int axis)
        {
            var result = (float[])scale.Clone();
            result[axis] = -result[axis];
            return result;
        }

        /// <summary>
        /// Reflects a pose across the plane through <paramref name="centre"/> normal to world axis
        /// <paramref name="worldAxis"/>. The local axis nearest that world axis has its scale negated, so the returned
        /// rotation stays proper and <c>R'·S' = M·R·S</c>. <paramref name="scale"/> acts in the frame of
        /// <paramref name="rot"/>: for a piece with a native rotation pass <c>rot * nativeRotation</c> and multiply the
        /// result by its inverse.
        /// </summary>
        public static (Vec3 pos, Quat rot, float[] scale) MirrorAbout(Vec3 pos, Quat rot, float[] scale, int worldAxis, Vec3 centre)
        {
            var axes = new[] { rot * new Vec3(1, 0, 0), rot * new Vec3(0, 1, 0), rot * new Vec3(0, 0, 1) };
            int local = 0;
            for (int i = 1; i < 3; i++)
                if (Math.Abs(Component(axes[i], worldAxis)) > Math.Abs(Component(axes[local], worldAxis))) local = i;
            axes[local] = new Vec3(0, 0, 0) - axes[local];

            var newRot = Quat.LookRotation(Reflect(axes[2], worldAxis), Reflect(axes[1], worldAxis));
            var newPos = centre + Reflect(pos - centre, worldAxis);
            return (newPos, newRot, MirrorScale(scale, local));
        }

        /// <summary>
        /// The object-frame scale index (0, 1, 2) whose axis, after <paramref name="nativeRotation"/>, lies along pose
        /// axis <paramref name="poseAxis"/> (the largest component; ties go to the lowest index). Map scale is indexed in
        /// the native frame, so mirroring a piece along its pose X / Y / Z negates this index:
        /// <c>MirrorScale(scale, ObjectAxisFor(nativeRotation, poseAxis))</c>.
        /// </summary>
        public static int ObjectAxisFor(Quat nativeRotation, int poseAxis)
        {
            int best = 0;
            float bestAbs = -1f;
            for (int i = 0; i < 3; i++)
            {
                var a = nativeRotation * new Vec3(i == 0 ? 1 : 0, i == 1 ? 1 : 0, i == 2 ? 1 : 0);
                float c = Math.Abs(Component(a, poseAxis));
                if (c > bestAbs + 1e-6f) { best = i; bestAbs = c; }
            }
            return best;
        }

        /// <summary>
        /// Mirrors one piece along its pose axis <paramref name="poseAxis"/> with its visual centre fixed (as the scale
        /// tool scales): the object scale index from <see cref="ObjectAxisFor"/> is negated and the pivot moves by
        /// <see cref="PoseMath.ScaleAbout"/>. <paramref name="boundsCentre"/>: the centre at scale 1 in the pose frame.
        /// The rotation doesn't change.
        /// </summary>
        public static (Vec3 pos, float[] scale) MirrorInPlace(Vec3 pos, Quat rot, float[] scale, Vec3 boundsCentre, Quat nativeRotation, int poseAxis)
        {
            var after = MirrorScale(scale, ObjectAxisFor(nativeRotation, poseAxis));
            var newPos = PoseMath.ScaleAbout(pos, rot, boundsCentre, nativeRotation,
                new Vec3(scale[0], scale[1], scale[2]), new Vec3(after[0], after[1], after[2]));
            return (newPos, after);
        }

        /// <summary>Turns a pose by the world rotation <paramref name="turn"/> about <paramref name="pivot"/>.</summary>
        public static (Vec3 pos, Quat rot) RotateAbout(Vec3 pos, Quat rot, Vec3 pivot, Quat turn) =>
            (pivot + turn * (pos - pivot), turn * rot);

        private static float Component(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        private static Vec3 Reflect(Vec3 v, int axis) =>
            new Vec3(axis == 0 ? -v.X : v.X, axis == 1 ? -v.Y : v.Y, axis == 2 ? -v.Z : v.Z);
    }
}
