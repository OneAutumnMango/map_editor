using System.Collections.Generic;
using MapMaker.Format;
using MapMaker.Format.Catalog;
using TMPro;
using UnityEngine;

namespace MapMaker.Building
{
    /// <summary>Gives a built "Signs &amp; Decor" object its piece's colour and text.</summary>
    public static class AssetStyle
    {
        private const int MaxBadColors = 20; // a map file can hold any number of different ones
        private static readonly HashSet<string> BadColors = new HashSet<string>(); // warned about once each

        /// <summary>
        /// Safe to call again on the same object; nothing for other pieces. <paramref name="go"/> must be active, so
        /// that the text is built.
        /// </summary>
        public static void Apply(GameObject go, PieceRef piece)
        {
            if (!go || !AssetIds.TryGet(piece.Piece, out var asset)) return;
            var color = AssetMeshes.Parse(ColorOf(asset, piece.Color));
            var tint = go.transform.Find(AssetMeshes.TintName);
            if (tint) tint.GetComponent<MeshRenderer>().sharedMaterial = AssetMeshes.MaterialFor(color);

            var child = go.transform.Find(AssetMeshes.LabelName); // none: no text on this item, or no font
            if (!child) return;
            var label = child.GetComponent<TMP_Text>();
            if (!tint) label.color = color; // bare text; on a board the writing stays dark
            label.text = AssetIds.CleanText(piece.Text) ?? asset.DefaultText ?? "";
            // A mirrored piece would show the letters backwards: mirror them back.
            child.localScale = new Vector3(AssetIds.FlipsLabel(asset.Id, piece.Scale) ? -1f : 1f, 1f, 1f);
            child.gameObject.SetActive(label.text.Length > 0);
            AssetMeshes.RefreshLabels(go);
        }

        private static string ColorOf(AssetInfo asset, string color)
        {
            if (AssetIds.IsColor(color)) return color;
            if (!string.IsNullOrEmpty(color) && BadColors.Count < MaxBadColors)
            {
                var shown = AssetIds.ForLog(color);
                if (BadColors.Add(shown))
                    Plugin.Log.LogWarning($"Signs & Decor: '{shown}' is not a #RRGGBB colour, using the item's own");
            }
            return asset.DefaultColor;
        }
    }
}
