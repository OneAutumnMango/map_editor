using System.Collections.Generic;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class BlueprintTextTests
    {
        [Fact]
        public void Place_CleansPieceText()
        {
            var blueprint = new MapDocument { Pieces = new List<PieceRef>() };
            foreach (var text in new[] { "a\nb", "   ", new string('a', 100) })
                blueprint.Pieces.Add(new PieceRef { Piece = "asset/sign-text", Text = text });
            var map = new MapDocument { Pieces = new List<PieceRef>() };

            Blueprints.Place(map, blueprint, new Vec3(0, 0, 0), new Quat(0, 0, 0, 1), _ => true, out _).Do(map, new List<EditChange>());

            Assert.Equal("ab", map.Pieces[0].Text);
            Assert.Null(map.Pieces[1].Text);
            Assert.Equal(64, map.Pieces[2].Text.Length);
        }
    }
}
