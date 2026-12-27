using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MapEditor.Format.Records
{
    /// <summary>
    /// Fingerprint of everything that changes how a map plays: host, laps, pieces in order, start and finish.
    /// Records and author times are only valid for the layout they were set on.
    /// </summary>
    public static class LayoutHash
    {
        /// <summary>First 8 lowercase hex characters of the SHA-256 of the layout.</summary>
        public static string Of(MapDocument d)
        {
            var s = new StringBuilder();
            Text(s, d.Host);
            s.Append(d.Laps.ToString(CultureInfo.InvariantCulture)).Append(';');
            foreach (var p in d.Pieces)
            {
                s.Append('P');
                Text(s, p.Piece);
                Numbers(s, p.Pos);
                Numbers(s, p.Rot);
                Numbers(s, p.Scale);
                Text(s, p.Surface);
            }
            Marker(s, 'S', d.Markers.Start);
            Marker(s, 'F', d.Markers.Finish);

            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s.ToString()));
                return BitConverter.ToString(h, 0, 4).Replace("-", "").ToLowerInvariant();
            }
        }

        // Length-prefixed, so no value can imitate a separator.
        private static void Text(StringBuilder s, string value)
        {
            value = value ?? "";
            s.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        private static void Numbers(StringBuilder s, float[] values)
        {
            // Whole thousandths; adding 0.0 turns -0 into 0.
            foreach (float v in values)
                s.Append((Math.Round(v * 1000.0) + 0.0).ToString("F0", CultureInfo.InvariantCulture)).Append(',');
        }

        private static void Marker(StringBuilder s, char tag, Pose pose)
        {
            if (pose == null) return;
            s.Append(tag);
            Numbers(s, pose.Pos);
            Numbers(s, pose.Rot);
        }
    }
}
