using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MapMaker.Format.Catalog;

namespace MapMaker.Format.Records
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
                // Cars pass through non-solid assets; text and colour never count.
                if (AssetIds.TryGet(p.Piece, out var asset) && !asset.Solid) continue;
                s.Append('P');
                Text(s, p.Piece);
                Numbers(s, p.Pos);
                Numbers(s, p.Rot);
                Numbers(s, p.Scale);
                // A preset counts by what it does, not by its name or colour.
                Surface(s, d, p.Surface);
                if (string.IsNullOrEmpty(p.EdgeSurface)) continue; // older maps keep their hash
                s.Append('E');
                Surface(s, d, p.EdgeSurface);
            }
            Marker(s, 'S', d.Markers.Start);
            Marker(s, 'F', d.Markers.Finish);

            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s.ToString()));
                return BitConverter.ToString(h, 0, 4).Replace("-", "").ToLowerInvariant();
            }
        }

        private static void Surface(StringBuilder s, MapDocument d, string name)
        {
            var preset = d.FindSurface(name);
            if (preset == null) Text(s, name);
            else Preset(s, preset);
        }

        // Length-prefixed, so no value can imitate a separator.
        private static void Text(StringBuilder s, string value)
        {
            value = value ?? "";
            s.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        private static void Numbers(StringBuilder s, float[] values)
        {
            foreach (float v in values)
                s.Append(Thousandths(v)).Append(',');
        }

        // Whole thousandths; adding 0.0 turns -0 into 0.
        private static string Thousandths(float v) =>
            (Math.Round(v * 1000.0) + 0.0).ToString("F0", CultureInfo.InvariantCulture);

        private static void Preset(StringBuilder s, SurfacePreset p)
        {
            s.Append('Q');
            Text(s, p.Base);
            foreach (float? v in new[] { p.Acceleration, p.Friction, p.Grip, p.DriftFriction, p.Magnet, p.MagnetGrab, p.MagnetRelease })
                Text(s, v.HasValue ? Thousandths(v.Value) : "");
            if (p.Slowdown > 0)
            {
                s.Append('S');
                Text(s, Thousandths(p.Slowdown));
            }
            if (p.Magma) s.Append('M'); // only when set, so older presets keep their hash
            if (p.Locked) s.Append('L');
            if (p.MagmaTime is float time)
            {
                s.Append('T');
                Text(s, Thousandths(time));
            }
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
