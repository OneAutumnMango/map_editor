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
        public void Tree_PutsObstaclesUnderTraps()
        {
            var root = PieceTreeLayout.Build(new[]
            {
                new PieceTreeItem { Id = "obstacle/Spikes", Family = "Traps", ShapeCode = "Static", ShapeLabel = "Static" },
                Tile("Snake", "R001", "Flat", PieceFamilies.Straight),
                new PieceTreeItem { Id = "biome/Sand/Cactus", Family = PieceFamilies.Scenery, ShapeCode = "Sand", ShapeLabel = "Cactus", IsScenery = true },
            });
            Assert.Equal(new[] { PieceFamilies.Straight, "Traps", PieceFamilies.Scenery }, root.Children.Select(c => c.Name));
            var group = root.Children[1].Children.Single();
            Assert.Equal("Traps > Static", group.Path);
            Assert.Equal("obstacle/Spikes", group.PieceIds.Single());
        }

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
            Assert.Equal(new[] { PieceFamilies.Straight, PieceFamilies.Curve, PieceFamilies.Structure, PieceFamilies.Scenery }, root.Children.Select(c => c.Name));
            var straight = root.Children[0];
            Assert.Equal("R001 · Flat", straight.Children.Single().Name);
            Assert.Equal(new[] { "road · B101 · 100x100x100" }, straight.Children[0].Children.Select(c => c.Name));
            Assert.Equal("Structure > R001 · Flat > vertical · B101 · 100x100x100", root.Children[2].Children[0].Children[0].Path);
            var curveCode = root.Children[1].Children.Single();
            Assert.Equal(2, curveCode.Count);
            var variant = curveCode.Children.Single();
            Assert.Equal(new[] { "Aqueduc", "Snake" }, variant.Children.Select(c => c.Name));
            Assert.Equal("tile/R017B101/100x100x100/road/Aqueduc", variant.Children[0].PieceIds.Single());
            Assert.Equal("Curve > R017 · R10 flat > road · B101 · 100x100x100 > Aqueduc", variant.Children[0].Path);
            var scenery = root.Children[3];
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
        public void NonRoadUsage_IsFiledUnderStructure_KeepingShapeAndVariant_AndIds()
        {
            var support = Tile("Bridge", "R163", "Pipe outer (convex) straight", PieceFamilies.Pipe, PieceUsage.Vertical);
            var arch = Tile("Aqueduc", "R016", "Banked straight", PieceFamilies.Bank, PieceUsage.UpsideDown);
            var tilted = Tile("Taiga", "R001", "Flat", PieceFamilies.Straight, PieceUsage.Other);
            var pipeRoad = Tile("Bridge", "R163", "Pipe outer (convex) straight", PieceFamilies.Pipe);
            var mound = Tile("Sand storm", "R060", "Mound quarter", PieceFamilies.Obstacle, PieceUsage.UpsideDown);
            var root = PieceTreeLayout.Build(new[] { support, arch, tilted, pipeRoad, mound });
            Assert.Equal(new[] { PieceFamilies.Pipe, PieceFamilies.Structure, PieceFamilies.Obstacle }, root.Children.Select(c => c.Name));
            var structure = root.Children.Single(c => c.Name == PieceFamilies.Structure);
            Assert.Equal(3, structure.Count);
            var leaf = PieceTreeBuilder.Walk(structure).Single(n => n.PieceIds.Contains(support.Id));
            Assert.Equal("Structure > R163 · Pipe outer (convex) straight > vertical · B101 · 100x100x100 > Bridge", leaf.Path);
            Assert.Equal("tile/R163B101/100x100x100/vertical/Bridge", support.Id);
            Assert.Single(root.Children.Single(c => c.Name == PieceFamilies.Pipe).Children.Single().Children); // only the road variant
            Assert.Equal(PieceFamilies.Obstacle, PieceTreeLayout.TreeFamily(mound));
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
