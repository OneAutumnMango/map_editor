namespace MapEditor.Format.Records
{
    public enum Medal { None, Bronze, Silver, Gold, Author }

    /// <summary>Medal times derived from a map's author time (Trackmania's rule).</summary>
    public static class Medals
    {
        /// <summary>True when the map's author time was set on its current layout.</summary>
        public static bool HasAuthorTime(MapDocument d) => d.AuthorTimeMs > 0 && d.AuthorLayout == LayoutHash.Of(d);

        /// <summary>Times in milliseconds: the next whole second above author x 1.06, x 1.2 and x 1.5.</summary>
        public static (int gold, int silver, int bronze) For(int authorMs) =>
            (Threshold(authorMs, 106), Threshold(authorMs, 120), Threshold(authorMs, 150));

        /// <summary>Best medal for a run; a time equal to a threshold earns it. No author time, no medal.</summary>
        public static Medal Earned(int runMs, int authorMs)
        {
            if (authorMs <= 0) return Medal.None;
            if (runMs <= authorMs) return Medal.Author;
            var (gold, silver, bronze) = For(authorMs);
            if (runMs <= gold) return Medal.Gold;
            if (runMs <= silver) return Medal.Silver;
            return runMs <= bronze ? Medal.Bronze : Medal.None;
        }

        /// <summary>A time as <c>1:13.000</c>.</summary>
        public static string Format(int ms) =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}", ms / 60000, ms / 1000 % 60, ms % 1000);

        /// <summary>The medal a run earned with the time it takes, e.g. <c>Silver medal (1:13.000)</c>; null for none.</summary>
        public static string Describe(int runMs, int authorMs)
        {
            var medal = Earned(runMs, authorMs);
            if (medal == Medal.None) return null;
            var (gold, silver, bronze) = For(authorMs);
            int time = medal == Medal.Author ? authorMs : medal == Medal.Gold ? gold : medal == Medal.Silver ? silver : bronze;
            return $"{medal} medal ({Format(time)})";
        }

        // Integer maths, so exact multiples do not depend on float rounding; capped for absurd file values.
        private static int Threshold(int authorMs, int percent) =>
            (int)System.Math.Min((authorMs * (long)percent / 100000 + 1) * 1000, int.MaxValue);
    }
}
