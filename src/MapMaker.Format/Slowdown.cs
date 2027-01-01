using System;

namespace MapMaker.Format
{
    /// <summary>
    /// A penalty surface, as Trackmania's penalty grass: a fast car loses speed steadily for as long as it is on it,
    /// throttle or not, down to a quarter of the top speed. A slower car drives as usual up to there.
    /// </summary>
    public static class Slowdown
    {
        /// <summary>Share of the top speed the surface never brakes below: 40 km/h at the default top speed.</summary>
        private const float Floor = 0.25f;
        /// <summary>Share of the top speed lost per second at strength 1.</summary>
        private const float Loss = 0.4f;

        /// <summary>
        /// The speed the car may have now. <paramref name="last"/> is what it had on the previous tick on the
        /// surface, or <paramref name="speed"/> on the first.
        /// </summary>
        public static float Apply(float last, float speed, float maxSpeed, float amount, float delta)
        {
            if (amount <= 0f) return speed;
            return Math.Min(speed, Math.Max(maxSpeed * Floor, last - maxSpeed * Loss * amount * delta));
        }
    }
}
