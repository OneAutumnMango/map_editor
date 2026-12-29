using System.Linq;
using MapMaker.Format.Catalog;
using Xunit;

namespace MapMaker.Format.Tests.Catalog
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
            var all = root.Children.Single();
            Assert.Equal(new[] { PieceFamilies.Straight, "Traps", PieceFamilies.Scenery }, all.Children.Select(c => c.Name));
            var traps = all.Children[1];
            Assert.Equal("All > Traps", traps.Path);
            Assert.Equal("obstacle/Spikes", traps.PieceIds.Single());
        }

        [Fact]
        public void Layout_AllThenFamilies_WithNothingBelow()
        {
            var root = PieceTreeLayout.Build(new[]
            {
                Tile("Snake", "R017", "R10 flat", PieceFamilies.Curve),
                Tile("Aqueduc", "R017", "R10 flat", PieceFamilies.Curve),
                Tile("Aqueduc", "R001", "Flat", PieceFamilies.Straight, PieceUsage.Vertical),
                Tile("Snake", "R001", "Flat", PieceFamilies.Straight),
            });
            var all = root.Children.Single();
            Assert.Equal(PieceTreeLayout.AllName, all.Name);
            Assert.Equal(4, all.Count);
            Assert.Equal(new[] { PieceFamilies.Straight, PieceFamilies.Curve, PieceFamilies.Structure }, all.Children.Select(c => c.Name));
            Assert.All(all.Children, c => Assert.Empty(c.Children));
            Assert.Equal(2, all.Children[1].PieceIds.Count);
        }

        [Fact]
        public void NonRoadUsage_IsFiledUnderStructure_KeepingIds()
        {
            var support = Tile("Bridge", "R163", "Pipe outer (convex) straight", PieceFamilies.Pipe, PieceUsage.Vertical);
            var arch = Tile("Aqueduc", "R016", "Banked straight", PieceFamilies.Bank, PieceUsage.UpsideDown);
            var tilted = Tile("Taiga", "R001", "Flat", PieceFamilies.Straight, PieceUsage.Other);
            var pipeRoad = Tile("Bridge", "R163", "Pipe outer (convex) straight", PieceFamilies.Pipe);
            var mound = Tile("Sand storm", "R060", "Mound quarter", PieceFamilies.Obstacle, PieceUsage.UpsideDown);
            var all = PieceTreeLayout.Build(new[] { support, arch, tilted, pipeRoad, mound }).Children.Single();
            Assert.Equal(new[] { PieceFamilies.Pipe, PieceFamilies.Structure, PieceFamilies.Obstacle }, all.Children.Select(c => c.Name));
            var structure = all.Children.Single(c => c.Name == PieceFamilies.Structure);
            Assert.Equal(3, structure.Count);
            Assert.Contains(support.Id, structure.PieceIds);
            Assert.Equal("tile/R163B101/100x100x100/vertical/Bridge", support.Id);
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
            Assert.StartsWith("All pieces (1)\n  All (1)\n    Straight (1)\n", text);
        }
    }
}
