using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Format.Catalog
{
    /// <summary>One "Signs &amp; Decor" asset and its traits.</summary>
    public sealed class AssetInfo
    {
        public string Id { get; }
        public string DisplayName { get; }
        /// <summary>Cars collide with it.</summary>
        public bool Solid { get; }
        public bool HasText { get; }
        /// <summary>Lies on the surface under it.</summary>
        public bool Drapes { get; }
        /// <summary><c>#RRGGBB</c>.</summary>
        public string DefaultColor { get; }
        /// <summary>What it reads without <see cref="PieceRef.Text"/>; null = no writing.</summary>
        public string DefaultText { get; }

        internal AssetInfo(string name, string displayName, bool solid, bool hasText, bool drapes, string color, string text)
        {
            Id = AssetIds.Prefix + name;
            DisplayName = displayName;
            Solid = solid;
            HasText = hasText;
            Drapes = drapes;
            DefaultColor = color;
            DefaultText = text;
        }
    }

    /// <summary>Piece ids of the map maker's own assets: <c>asset/&lt;name&gt;</c>.</summary>
    public static class AssetIds
    {
        public const string Prefix = "asset/";

        public static IReadOnlyList<AssetInfo> All { get; } = Array.AsReadOnly(new[]
        {
            //            name                   display name            solid  text   drapes colour     default text
            new AssetInfo("flat-arrow-straight", "Flat arrow (straight)", false, false, false, "#FFCC00", null),
            new AssetInfo("flat-arrow-left", "Flat arrow (left)", false, false, false, "#FFCC00", null),
            new AssetInfo("flat-arrow-right", "Flat arrow (right)", false, false, false, "#FFCC00", null),
            new AssetInfo("flat-arrow-uturn", "Flat arrow (U-turn)", false, false, false, "#FFCC00", null),
            new AssetInfo("flat-text", "Flat text", false, true, true, "#FFFFFF", "TEXT"),
            new AssetInfo("sign-arrow", "Arrow sign", true, false, false, "#FFCC00", null),
            new AssetInfo("sign-text", "Blank sign", true, true, false, "#FFFFFF", null),
            new AssetInfo("float-arrow", "Floating arrow", false, false, false, "#FFCC00", null),
            new AssetInfo("float-text", "Floating text", false, true, false, "#FFFFFF", "TEXT"),
            new AssetInfo("cone", "Cone", true, false, false, "#FF6A00", null),
            new AssetInfo("block", "Coloured block", true, false, false, "#3A7BFF", null),
            new AssetInfo("light-strip", "Light strip", false, false, false, "#40E0FF", null),
        });

        /// <summary>True for any <c>asset/</c> id, known to this build or not.</summary>
        public static bool IsAsset(string id) => id != null && id.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>True for <c>#RRGGBB</c>, the only form <see cref="PieceRef.Color"/> takes.</summary>
        public static bool IsColor(string color)
        {
            if (color == null || color.Length != 7 || color[0] != '#') return false;
            for (int i = 1; i < 7; i++)
                if (!Uri.IsHexDigit(color[i])) return false;
            return true;
        }

        /// <summary>
        /// Typed or pasted text as <see cref="PieceRef.Text"/> takes it: one line, no control characters, at most
        /// <see cref="MapValidator.MaxPieceTextLength"/> characters; null (the item's own) when nothing is left.
        /// </summary>
        public static string CleanText(string typed)
        {
            var clean = new string((typed ?? "").Where(c => !char.IsControl(c) && c != '\u2028' && c != '\u2029')
                .Take(MapValidator.MaxPieceTextLength).ToArray());
            return clean.Length == 0 ? null : clean;
        }

        public static bool TryGet(string id, out AssetInfo info)
        {
            foreach (var a in All)
                if (a.Id == id)
                {
                    info = a;
                    return true;
                }
            info = null;
            return false;
        }
    }
}
