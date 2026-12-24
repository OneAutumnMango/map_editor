using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MapEditor.Format.Catalog
{
    /// <summary>How a tile type is placed in its stock level (from its rotation, not its shape).</summary>
    public static class PieceUsage
    {
        /// <summary>Upright: canonical +Z axis (the road normal) points up.</summary>
        public const string Road = "road";
        /// <summary>Upside down: the road normal points down.</summary>
        public const string UpsideDown = "upside-down";
        /// <summary>Stood on an edge: the road normal is horizontal (walls, pillars, supports).</summary>
        public const string Vertical = "vertical";
        /// <summary>Tilted at some other angle.</summary>
        public const string Other = "other";

        /// <summary>
        /// Usage from the world-space Y component of the tile's canonical "up" axis (its local +Z, which
        /// Euler(270,0,0) maps to world up). Tolerance about 11 degrees.
        /// </summary>
        public static string FromUpY(float upY)
        {
            if (upY >= 0.98f) return Road;
            if (upY <= -0.98f) return UpsideDown;
            if (Math.Abs(upY) <= 0.2f) return Vertical;
            return Other;
        }
    }

    /// <summary>Stable, level-order-independent catalog ids (see the Core spec, "Piece catalog and ids").</summary>
    public static class PieceIds
    {
        public const string TilePrefix = "tile/";
        public const string BiomePrefix = "biome/";

        private static readonly Regex CodeRegex = new Regex(@"\A(R\d{3}|Border\d{3})", RegexOptions.CultureInvariant);
        private static readonly Regex LegacyRegex = new Regex(@"\A([^/]+)/(tile|prop)/(.+)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline);

        /// <summary>Compact scale key: lossyScale components rounded to integers, e.g. <c>100x100x1000</c>.</summary>
        public static string ScaleKey(float x, float y, float z) => Int(x) + "x" + Int(y) + "x" + Int(z);

        private static string Int(float v)
        {
            long r = (long)Math.Round((double)v, MidpointRounding.AwayFromZero);
            return (r == 0 ? 0 : r).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary><c>tile/&lt;mesh&gt;/&lt;scaleKey&gt;/&lt;usage&gt;/&lt;level&gt;</c>.</summary>
        public static string Tile(string mesh, string scaleKey, string usage, string level) =>
            TilePrefix + Segment(mesh) + "/" + scaleKey + "/" + usage + "/" + Segment(level);

        /// <summary><c>biome/&lt;prefab&gt;/&lt;path&gt;</c>; <paramref name="path"/> comes from <see cref="PathSegment"/>s joined with '/'.</summary>
        public static string Biome(string prefab, string path) => BiomePrefix + Segment(prefab) + "/" + path;

        /// <summary>
        /// One transform-path segment of a biome prop id: the object's name, plus <c>~&lt;siblingIndex&gt;</c> when a
        /// sibling has the same name (so the id never depends on harvest order).
        /// </summary>
        public static string PathSegment(string name, int siblingIndex, bool nameIsDuplicated) =>
            nameIsDuplicated ? Segment(name) + "~" + siblingIndex.ToString(CultureInfo.InvariantCulture) : Segment(name);

        /// <summary>A name made safe for use as one id segment ('/' would split it).</summary>
        public static string Segment(string s) => string.IsNullOrEmpty(s) ? "_" : s.Replace('/', '_');

        /// <summary>Shape code of a mesh name: <c>R001B101</c> gives <c>R001</c>, <c>Border016B101</c> gives <c>Border016</c>;
        /// otherwise the name without a <c>.001</c>-style suffix.</summary>
        public static string ShapeCode(string mesh)
        {
            if (string.IsNullOrEmpty(mesh)) return "";
            var m = CodeRegex.Match(mesh);
            if (m.Success) return m.Value;
            int dot = mesh.IndexOf('.');
            return dot > 0 ? mesh.Substring(0, dot) : mesh;
        }

        /// <summary>
        /// Splits a pre-0.2 id <c>&lt;level&gt;/(tile|prop)/&lt;key&gt;</c>. Returns false for anything else, including
        /// the current <c>tile/...</c> and <c>biome/...</c> ids.
        /// </summary>
        public static bool TryParseLegacy(string id, out string level, out string kind, out string key)
        {
            level = kind = key = null;
            if (string.IsNullOrEmpty(id) || id.StartsWith(TilePrefix, StringComparison.Ordinal) || id.StartsWith(BiomePrefix, StringComparison.Ordinal))
                return false;
            var m = LegacyRegex.Match(id);
            if (!m.Success) return false;
            level = m.Groups[1].Value; kind = m.Groups[2].Value; key = m.Groups[3].Value;
            return true;
        }

        /// <summary>Old harvest-order de-duplication suffix: first occurrence keeps the id, the n-th (n &gt;= 2) gets <c>#n</c>.</summary>
        public static string LegacyDuplicate(string baseId, int occurrence) =>
            occurrence <= 1 ? baseId : baseId + "#" + occurrence.ToString(CultureInfo.InvariantCulture);
    }
}
