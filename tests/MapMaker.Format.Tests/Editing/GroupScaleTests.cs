using System;
using System.IO;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class GroupScaleTests
    {
        private static readonly Vec3 Zero = new Vec3(0, 0, 0);

        private static void Near(Vec3 e, Vec3 a) =>
            Assert.True(Math.Abs(e.X - a.X) < 1e-4f && Math.Abs(e.Y - a.Y) < 1e-4f && Math.Abs(e.Z - a.Z) < 1e-4f, $"expected {e}, got {a}");

        [Fact]
        public void ScaleInGroup_Uniform_ShrinksTheGapsToo()
        {
            var one = new Vec3(1, 1, 1);
            var r = PoseMath.ScaleInGroup(new Vec3(10, 0, 0), Quat.Identity, Zero, Quat.Identity, one, Zero, null, 0.5f);
            Near(new Vec3(5, 0, 0), r.pos);
            Near(new Vec3(0.5f, 0.5f, 0.5f), r.scale);
        }

        [Fact]
        public void ScaleInGroup_OneDirection_UsesEachPiecesOwnAxisAlongIt()
        {
            // Turned 90 degrees, the piece's local Z lies along world X.
            var turned = Quat.AngleAxis(90, new Vec3(0, 1, 0));
            var r = PoseMath.ScaleInGroup(new Vec3(10, 0, 4), turned, Zero, Quat.Identity, new Vec3(1, 1, 1), Zero, new Vec3(1, 0, 0), 2f);
            Near(new Vec3(20, 0, 4), r.pos);
            Near(new Vec3(1, 1, 2), r.scale);
        }

        [Fact]
        public void ScaleInGroup_AloneAboutItsCentre_StaysCentred()
        {
            var bounds = new Vec3(3, 0, 0);
            var r = PoseMath.ScaleInGroup(Zero, Quat.Identity, bounds, Quat.Identity, new Vec3(1, 1, 1), bounds, new Vec3(1, 0, 0), 2f);
            Near(new Vec3(-3, 0, 0), r.pos);
        }

        [Fact]
        public void LimitFactor_HoldsTheWholeGroup()
        {
            Assert.Equal(0.5f, PoseMath.LimitFactor(0.001f, new[] { 1f, -0.1f }), 4);
            Assert.Equal(2f, PoseMath.LimitFactor(50f, new[] { 50f, 1f }), 4);
            Assert.Equal(1f, PoseMath.LimitFactor(1f, new[] { 200f }));
        }

        [Fact]
        public void Blueprint_SaveLoadPlace_KeepsLayoutAndSurfaces_OneUndoStep()
        {
            var d = new MapDocument();
            d.Surfaces.Add(new SurfacePreset { Name = "Slick" });
            foreach (var x in new[] { 10f, 14f })
                d.Pieces.Add(new PieceRef { Piece = "tile/a", Pos = new[] { x, 0, 0 }, Rot = new float[] { 0, 0, 0, 1 }, Scale = new float[] { 1, 1, 1 }, Surface = "Slick" });
            var dir = Path.Combine(Path.GetTempPath(), "bp-" + Guid.NewGuid());
            try
            {
                var made = Blueprints.Create(d, new[] { 0, 1 }, new Vec3(12.3f, 0, 0));
                Assert.Equal("a b", Blueprints.Save(dir, "a b?", made));
                Assert.Equal("a b 2", Blueprints.Save(dir, "a b", made));
                var loaded = Blueprints.Load(dir, "a b");
                Assert.Equal(-2f, loaded.Pieces[0].Pos[0]);

                var other = new EditSession(new MapDocument());
                var turn = Quat.AngleAxis(90, new Vec3(0, 1, 0));
                other.Execute(Blueprints.Place(other.Doc, loaded, new Vec3(100, 0, 0), turn, _ => false, out var missing));
                Assert.Empty(missing);
                Near(new Vec3(100, 0, 2), new Vec3(other.Doc.Pieces[0].Pos[0], other.Doc.Pieces[0].Pos[1], other.Doc.Pieces[0].Pos[2]));
                Assert.Equal("Slick", other.Doc.Pieces[1].Surface);
                Assert.Single(other.Doc.Surfaces);
                Assert.True(other.Undo());
                Assert.Empty(other.Doc.Pieces);
                Assert.Empty(other.Doc.Surfaces);

                Blueprints.Delete(dir, "a b");
                Assert.Equal(new[] { "a b 2" }, Blueprints.List(dir));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
