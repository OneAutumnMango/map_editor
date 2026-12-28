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
    }
}
