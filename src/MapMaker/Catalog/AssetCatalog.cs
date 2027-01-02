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
        private const float BoardDepth = 0.1f, ArrowThickness = 0.2f;
        private static readonly Vector3 Strip = new Vector3(0.15f, 4f, 0.15f);
        private const string Dark = "#101010", Grey = "#808080";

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
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Extrude(xz, triangles, 0f, ArrowThickness, v => v), color);
                    break;
                case "flat-text":
                    AssetMeshes.Area(root, AssetMeshes.Rectangle(FlatText.x, FlatText.y, (x, z) => new Vector3(x, FlatLift, z)));
                    AssetMeshes.Label(root, asset.DefaultText, FlatText, new Vector3(0f, FlatLift, 0f), Quaternion.Euler(90f, 0f, 0f), color);
                    break;
                case "sign-arrow":
                    Sign(root, color);
                    // raised off the front of the board
                    SideArrow(root, "Arrow", new Vector3(0f, PostHeight + Board.y / 2, -BoardDepth / 2 - 0.01f), AssetMeshes.Parse(Dark), 0f, 0.05f);
                    break;
                case "sign-text":
                    Sign(root, color);
                    AssetMeshes.Label(root, asset.DefaultText ?? "", Content, new Vector3(0f, PostHeight + Board.y / 2, -BoardDepth / 2 - 0.01f),
                        Quaternion.identity, AssetMeshes.Parse(Dark));
                    break;
                case "float-arrow":
                    SideArrow(root, AssetMeshes.TintName, new Vector3(0f, Board.y / 2, 0f), color, -ArrowThickness / 2, ArrowThickness / 2);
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
                case "light-strip":
                    AssetMeshes.Part(root, AssetMeshes.TintName, AssetMeshes.Box(new Vector3(0f, Strip.y / 2, 0f), Strip, false), color);
                    break;
                default:
                    throw new InvalidOperationException("no shape for this asset");
            }
        }

        // The board is what takes the item colour; its writing or arrow is dark.
        private static void Sign(Transform root, Color color)
        {
            Posts(root, 1.5f);
            var board = AssetMeshes.Box(new Vector3(0f, PostHeight + Board.y / 2, 0f), new Vector3(Board.x, Board.y, BoardDepth), false);
            AssetMeshes.Part(root, AssetMeshes.TintName, board, color, true);
        }

        private static void Posts(Transform root, float x)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var post = AssetMeshes.Box(new Vector3(side * x, PostHeight / 2, 0f), new Vector3(PostSize, PostHeight, PostSize), true);
                AssetMeshes.Part(root, "Post", post, AssetMeshes.Parse(Grey), true);
            }
        }

        // The straight arrow turned upright to point right (+X); a mirrored scale makes it point left.
        // back and front are metres out of the centre's plane, toward the driver.
        private static void SideArrow(Transform root, string part, Vector3 centre, Color color, float back, float front)
        {
            var (xz, triangles) = ArrowShapes.Get("straight");
            float scale = Content.y / 4.5f; // 6 x 4 m lying on its side, fitted into the board's content area
            var mesh = AssetMeshes.Extrude(xz, triangles, back, front, v => centre + new Vector3(v.z * scale, -v.x * scale, -v.y));
            AssetMeshes.Part(root, part, mesh, color);
        }
    }
}
