using System.Linq;
using MapEditor.Format.Catalog;
using Xunit;

namespace MapEditor.Format.Tests.Catalog
{
    public class PieceTreeTests
    {
        private static PieceTreeItem Tile(string level, string code, string label, string family, string usage = PieceUsage.Road, string scale = "100x100x100", int n = 1) =>
            new PieceTreeItem
            {
                Id = PieceIds.Tile(code + "B101", scale, usage, level), Family = family, ShapeCode = code, ShapeLabel = label,
                Usage = usage, ScaleKey = scale, Mesh = code + "B101", Level = level, Instances = n,
            };

        [Fact]
        public void Layout_FamilyCodeVariantTrack_WithCounts()
        {
            var root = PieceTreeLayout.Build(new[]
            {
                Tile("Snake", "R017", "R10 flat", PieceFamilies.Curve),
                Tile("Aqueduc", "R017", "R10 flat", PieceFamilies.Curve),
                Tile("Aqueduc", "R001", "Flat", PieceFamilies.Straight, PieceUsage.Vertical),
                Tile("Snake", "R001", "Flat", PieceFamilies.Straight),
                new PieceTreeItem { Id = "biome/SandEnvironmentBiomeVisuals/Cactus", Family = PieceFamilies.Scenery, ShapeCode = "Sand", ShapeLabel = "Cactus", IsScenery = true },
            });
            Assert.Equal(5, root.Count);
            Assert.Equal(new[] { PieceFamilies.Straight, PieceFamilies.Curve, PieceFamilies.Scenery }, root.Children.Select(c => c.Name));
            var straight = root.Children[0];
            Assert.Equal("R001 · Flat", straight.Children.Single().Name);
            Assert.Equal(new[] { "road · B101 · 100x100x100", "vertical · B101 · 100x100x100" }, straight.Children[0].Children.Select(c => c.Name));
            var curveCode = root.Children[1].Children.Single();
            Assert.Equal(2, curveCode.Count);
            var variant = curveCode.Children.Single();
            Assert.Equal(new[] { "Aqueduc", "Snake" }, variant.Children.Select(c => c.Name));
            Assert.Equal("tile/R017B101/100x100x100/road/Aqueduc", variant.Children[0].PieceIds.Single());
            Assert.Equal("Curve > R017 · R10 flat > road · B101 · 100x100x100 > Aqueduc", variant.Children[0].Path);
            var scenery = root.Children[2];
            Assert.Equal("Scenery > Sand > Cactus", scenery.Children[0].Children[0].Path);
        }

        [Fact]
        public void CodeLabel_IsTheMostInstances_AndOthersShowOnTheVariant()
        {
            var root = PieceTreeLayout.Build(new[]
            {
                Tile("A", "R003", "medium 18% linear", PieceFamilies.Slope, n: 5),
                Tile("B", "R003", "gentle 8% linear", PieceFamilies.Slope, scale: "200x200x200", n: 2),
            });
            var code = root.Children.Single().Children.Single();
            Assert.Equal("R003 · medium 18% linear", code.Name);
            Assert.Contains(code.Children, v => v.Name == "road · B101 · 200x200x200 · gentle 8% linear");
            Assert.Contains(code.Children, v => v.Name == "road · B101 · 100x100x100");
        }

        [Fact]
        public void SecondLayoutSplit_ShowsOnTheLeaf()
        {
            var a = Tile("Aqueduc", "R001", "Flat", PieceFamilies.Straight);
            var b = Tile("Aqueduc", "R001", "Flat", PieceFamilies.Straight);
            b.Id += "~2";
            var variant = PieceTreeLayout.Build(new[] { a, b }).Children[0].Children[0].Children[0];
            Assert.Equal(new[] { "Aqueduc", "Aqueduc ~2" }, variant.Children.Select(c => c.Name));
            Assert.All(variant.Children, c => Assert.Single(c.PieceIds));
        }

        [Fact]
        public void Build_IsIndependentOfInputOrder()
        {
            var items = new[]
            {
                Tile("Snake", "R017", "R10 flat", PieceFamilies.Curve),
                Tile("Aqueduc", "R001", "Flat", PieceFamilies.Straight, PieceUsage.UpsideDown),
                Tile("Bridge", "R163", "Pipe", PieceFamilies.Pipe, PieceUsage.Vertical),
                Tile("Aqueduc", "R017", "R10 flat", PieceFamilies.Curve),
            };
            string a = PieceTreeBuilder.Render(PieceTreeLayout.Build(items), true);
            string b = PieceTreeBuilder.Render(PieceTreeLayout.Build(items.Reverse()), true);
            Assert.Equal(a, b);
        }

        [Fact]
        public void Render_IndentsWithCounts()
        {
            var root = PieceTreeLayout.Build(new[] { Tile("Snake", "R001", "Flat", PieceFamilies.Straight) });
            var text = PieceTreeBuilder.Render(root);
            Assert.StartsWith("All pieces (1)\n  Straight (1)\n    R001 · Flat (1)\n", text);
        }
    }
}
