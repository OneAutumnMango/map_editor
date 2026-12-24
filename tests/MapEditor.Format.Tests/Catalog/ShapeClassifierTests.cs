using System;
using System.IO;
using System.Linq;
using MapEditor.Format.Catalog;
using Xunit;

namespace MapEditor.Format.Tests.Catalog
{
    public class ShapeClassifierTests
    {
        private static ShapeProfile Sample(string mesh)
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "shape-profiles.txt"));
            return DumpProfileParser.Parse(text).Single(i => i.Profile.Mesh == mesh).Profile;
        }

        [Theory]
        [InlineData("R001B101", PieceFamilies.Straight, "Flat")]
        [InlineData("R109B000", PieceFamilies.Obstacle, "Wedge / pyramid face")]
        [InlineData("R163B000", PieceFamilies.Pipe, "Pipe outer (convex) straight")]
        [InlineData("R060B001", PieceFamilies.Bank, "Banked curve R10")]
        [InlineData("R004B101", PieceFamilies.Slope, "steep 45% linear")]
        [InlineData("R016B101", PieceFamilies.Bank, "Quarter-pipe / wall climb")]
        [InlineData("R043B111", PieceFamilies.Junction, "3-way split/merge")]
        [InlineData("R067B101", PieceFamilies.Bank, "Banked curve R30")]
        [InlineData("R017B101", PieceFamilies.Curve, "R10 flat")]
        [InlineData("R007B101", PieceFamilies.Slope, "medium 20% eased")]
        [InlineData("R172B000", PieceFamilies.Special, "Rail / bar")]
        [InlineData("R086B000", PieceFamilies.Structure, "Stretched instance (non-uniform scale)")]
        [InlineData("Border016B101I000", PieceFamilies.Structure, "Border wall/post (standalone)")]
        public void Rules_MatchTheNotes(string mesh, string family, string label)
        {
            var r = ShapeClassifier.ClassifyRules(Sample(mesh));
            Assert.Equal(family, r.Family);
            Assert.Equal(label, r.Label);
        }

        [Fact]
        public void Overrides_SandMoundQuarterIsAnObstacle()
        {
            var r = ShapeClassifier.Classify(Sample("R060B001"));
            Assert.Equal(PieceFamilies.Obstacle, r.Family);
        }

        [Fact]
        public void Overrides_FullMeshNameBeatsCodeAndStretchedIsKept()
        {
            var p = new ShapeProfile { Mesh = "R000B000", HasCollider = false };
            Assert.Equal(PieceFamilies.Special, ShapeClassifier.Classify(p).Family);
            Assert.Equal("Dead end / cap", ShapeClassifier.Classify(p).Label);
            var stretched = Sample("R172B000");
            stretched.Mesh = "R173B000";
            stretched.ScaleX = 40;
            Assert.Equal(PieceFamilies.Structure, ShapeClassifier.Classify(stretched).Family);
        }

        [Fact]
        public void Overrides_TableHasAboutEightEntriesInKnownFamilies()
        {
            Assert.InRange(ShapeClassifier.Overrides.Count, 6, 10);
            Assert.All(ShapeClassifier.Overrides.Values, o => Assert.Contains(o.Family, PieceFamilies.Ordered));
        }

        [Fact]
        public void NoCollider_IsStructure()
        {
            Assert.Equal(PieceFamilies.Structure, ShapeClassifier.Classify(new ShapeProfile { Mesh = "R999B000", HasCollider = false }).Family);
        }

        [Fact]
        public void Classification_IsDeterministic()
        {
            var a = ShapeClassifier.Classify(Sample("R043B111"));
            var b = ShapeClassifier.Classify(Sample("R043B111"));
            Assert.Equal(a.ToString(), b.ToString());
        }
    }
}
