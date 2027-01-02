using System;
using MapMaker.Building;
using MapMaker.Editor;
using MapMaker.Format.Catalog;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapMaker.Catalog
{
    /// <summary>
    /// The map maker's own assets as catalog pieces <c>asset/&lt;name&gt;</c> (<see cref="AssetIds"/>). Each prototype
    /// stands on its pivot (y = 0) and is read by a driver heading +Z, with identity native rotation and scale 1.
    /// </summary>
    public static class AssetCatalog
    {
        private const float FlatLift = 0.03f; // above the road it lies on, so the two do not flicker
        private const float PostHeight = 2f, PostSize = 0.15f;
        private static readonly Vector2 Board = new Vector2(4f, 2f), Content = new Vector2(3.8f, 1.8f), FlatText = new Vector2(8f, 2f);
        private const float BoardDepth = 0.1f;
        private const float BannerWidth = 16f, BannerPost = 0.3f, BannerClearance = 6f, ClothHeight = 1.5f, ClothDepth = 0.05f;
        private const string Dark = "#101010", Grey = "#808080", White = "#FFFFFF";

        /// <summary>Adds every asset to <paramref name="into"/>; one that fails is logged and left out.</summary>
        public static void Add(PieceCatalog into)
        {
            int added = 0;
            foreach (var asset in AssetIds.All)
            {
                if (into.Contains(asset.Id)) continue;
                try
                {
                    into.Add(Template(asset, into.Root));
                    added++;
                }
                catch (Exception e) { Plugin.Log.LogError($"Signs & Decor: '{asset.Id}' failed and was skipped: {e}"); }
            }
            Plugin.Log.LogInfo($"Signs & Decor: {added} pieces added");
        }

        private static PieceTemplate Template(AssetInfo asset, Transform holder)
        {
            // Built active and outside the catalog root, so that the text component wakes up.
            var go = new GameObject(asset.Id);
            try
            {
                Build(go.transform, asset);
                go.SetActive(false);
                go.transform.SetParent(holder, false);
                return new PieceTemplate
                {
                    Info = new PieceInfo
                    {
                        Id = asset.Id,
                        DisplayName = asset.DisplayName,
                        Kind = PieceKind.Prop,
                        NativeRotation = Quaternion.identity,
                        NativeScale = Vector3.one,
                        Family = PieceFamilies.SignsDecor,
                        ShapeCode = "",
                        ScaleKey = "",
                        Bounds = CentrePivot.ObjectLocalBounds(go), // native pose is identity: local = pose frame
                    },
                    Prototype = go,
                };
            }
            catch
            {
                UObject.DestroyImmediate(go);
                throw;
            }
        }

        private static void Build(Transform root, AssetInfo asset)
        {
            var color = AssetMeshes.Parse(asset.DefaultColor);
            string name = asset.Id.Substring(AssetIds.Prefix.Length);
            switch (name)
            {
                case "flat-arrow-straight":
                case "flat-arrow-left":
                case "flat-arrow-right":
                case "flat-arrow-uturn":
                    var (xz, triangles) = ArrowShapes.Get(name.Substring("flat-arrow-".Length));
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Flat(xz, triangles, (x, z) => new Vector3(x, FlatLift, z)), color);
                    break;
                case "flat-text":
                    AssetMeshes.Area(root, AssetMeshes.Rectangle(FlatText.x, FlatText.y, (x, z) => new Vector3(x, FlatLift, z)));
                    AssetMeshes.Label(root, asset.DefaultText, FlatText, new Vector3(0f, FlatLift, 0f), Quaternion.Euler(90f, 0f, 0f), color);
                    break;
                case "sign-arrow":
                    Sign(root, color);
                    SideArrow(root, "Arrow", new Vector3(0f, PostHeight + Board.y / 2, -BoardDepth / 2 - 0.01f), AssetMeshes.Parse(Dark), false);
                    break;
                case "sign-text":
                case "sign-jump":
                case "sign-danger":
                case "sign-slow":
                    Sign(root, color);
                    AssetMeshes.Label(root, asset.DefaultText, Content, new Vector3(0f, PostHeight + Board.y / 2, -BoardDepth / 2 - 0.01f),
                        Quaternion.identity, AssetMeshes.Parse(Dark));
                    break;
                case "float-arrow":
                    SideArrow(root, AssetMeshes.TintName, new Vector3(0f, Board.y / 2, 0f), color, true);
                    break;
                case "float-text":
                    var centre = new Vector3(0f, Board.y / 2, 0f);
                    AssetMeshes.Area(root, AssetMeshes.Rectangle(Content.x, Content.y, (x, y) => centre + new Vector3(x, y, 0f)));
                    AssetMeshes.Label(root, asset.DefaultText, Content, centre, Quaternion.identity, color);
                    break;
                case "cone":
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Cone(0.4f, 1.2f, 12), color, asset.Solid);
                    break;
                case "block":
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Box(new Vector3(0f, 1f, 0f), new Vector3(2f, 2f, 2f), true), color, asset.Solid);
                    break;
                case "banner":
                    float height = BannerClearance + ClothHeight, y = BannerClearance + ClothHeight / 2;
                    Posts(root, (BannerWidth - BannerPost) / 2, height, BannerPost);
                    var cloth = new Vector3(BannerWidth - 2 * BannerPost, ClothHeight, ClothDepth);
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Box(new Vector3(0f, y, 0f), cloth, false), color);
                    AssetMeshes.Label(root, asset.DefaultText, new Vector2(cloth.x - 0.4f, cloth.y - 0.2f), new Vector3(0f, y, -ClothDepth / 2 - 0.01f),
                        Quaternion.identity, AssetMeshes.Parse(White));
                    break;
                case "light-strip":
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Box(new Vector3(0f, 0.075f, 0f), new Vector3(4f, 0.15f, 0.15f), false), color);
                    break;
                default:
                    throw new InvalidOperationException("no shape for this asset");
            }
        }

        // The board is what takes the item colour; its writing or arrow is dark.
        private static void Sign(Transform root, Color color)
        {
            Posts(root, 1.5f, PostHeight, PostSize);
            var board = AssetMeshes.Box(new Vector3(0f, PostHeight + Board.y / 2, 0f), new Vector3(Board.x, Board.y, BoardDepth), false);
            AssetMeshes.Part(root, AssetMeshes.TintName, board, color, true);
        }

        private static void Posts(Transform root, float x, float height, float size)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var post = AssetMeshes.Box(new Vector3(side * x, height / 2, 0f), new Vector3(size, height, size), true);
                AssetMeshes.Part(root, "Post", post, AssetMeshes.Parse(Grey), true);
            }
        }

        // The straight arrow turned upright to point right (+X); a mirrored scale makes it point left.
        private static void SideArrow(Transform root, string part, Vector3 centre, Color color, bool doubleSided)
        {
            var (xz, triangles) = ArrowShapes.Get("straight");
            float scale = Content.y / 4.5f; // 6 x 4 m lying on its side, fitted into the board's content area
            var mesh = AssetMeshes.Flat(xz, triangles, (x, z) => centre + new Vector3(z, -x, 0f) * scale, doubleSided);
            AssetMeshes.Part(root, part, mesh, color);
        }
    }
}
