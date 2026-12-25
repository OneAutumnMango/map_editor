using System;

namespace MapEditor.Format.Editing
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
        public static Vec3 Scale(Vec3 a, Vec3 b) => new Vec3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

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
}
