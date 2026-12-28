using System;

namespace MapMaker.Format.Editing
{
    /// <summary>The maths behind rotating a piece with the mouse.</summary>
    public static class RotationInput
    {
        private const float DegreesPerPixel = 0.5f;

        /// <summary>
        /// The angle after dragging <paramref name="pixels"/> from <paramref name="startDeg"/>, snapped to
        /// <paramref name="snapStep"/> when that is positive, in (-180, 180].
        /// </summary>
        public static float Scrub(float startDeg, float pixels, float snapStep)
        {
            double deg = startDeg + pixels * DegreesPerPixel;
            if (snapStep > 0f) deg = Math.Round(deg / snapStep, MidpointRounding.AwayFromZero) * snapStep;
            deg %= 360.0;
            if (deg > 180.0) deg -= 360.0;
            else if (deg <= -180.0) deg += 360.0;
            return (float)deg;
        }

        /// <summary>The part of <paramref name="delta"/> that rotates about the unit vector <paramref name="axis"/>.</summary>
        public static Quat TwistAbout(Quat delta, Vec3 axis)
        {
            float d = delta.X * axis.X + delta.Y * axis.Y + delta.Z * axis.Z;
            double len = Math.Sqrt(d * d + delta.W * delta.W);
            if (len < 1e-6) return Quat.Identity; // a half turn about a perpendicular axis
            float s = (float)(d / len);
            return new Quat(axis.X * s, axis.Y * s, axis.Z * s, (float)(delta.W / len));
        }

        /// <summary>The signed angle of <see cref="TwistAbout"/> about <paramref name="axis"/>, in (-180, 180].</summary>
        public static float TwistDegrees(Quat delta, Vec3 axis)
        {
            var t = TwistAbout(delta, axis);
            float d = t.X * axis.X + t.Y * axis.Y + t.Z * axis.Z;
            float w = t.W;
            if (w < 0f) { d = -d; w = -w; } // q and -q are the same rotation
            return (float)(2.0 * Math.Atan2(d, w) * 180.0 / Math.PI);
        }

        /// <summary>
        /// <paramref name="start"/> turned about the world <paramref name="axis"/> by <paramref name="totalDeg"/> snapped
        /// to <paramref name="snapStep"/> (the angle turned is snapped, not the resulting Euler angles).
        /// </summary>
        public static Quat LockedRotation(Quat start, Vec3 axis, float totalDeg, float snapStep) =>
            Quat.AngleAxis(Snap.Angle(totalDeg, snapStep), axis) * start;
    }
}
