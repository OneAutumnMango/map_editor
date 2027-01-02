using System.Collections.Generic;
using System.Linq;
using MapMaker.Format.Catalog;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class AssetTests
    {
        private static PieceRef Asset(string name, string text = null, string color = null) =>
            new PieceRef { Piece = "asset/" + name, Text = text, Color = color };

        private static MapDocument Doc(params PieceRef[] pieces) => new MapDocument
        {
            Id = "author.assets",
            Host = "Snake",
            Difficulty = 1,
            Pieces = pieces.ToList(),
            Markers = new Markers { Start = new Pose(), Finish = new Pose() },
        };

        [Theory]
        [InlineData("flat-arrow-straight", false, false, "#FFCC00", null)]
        [InlineData("flat-arrow-left", false, false, "#FFCC00", null)]
        [InlineData("flat-arrow-right", false, false, "#FFCC00", null)]
        [InlineData("flat-arrow-uturn", false, false, "#FFCC00", null)]
        [InlineData("flat-text", false, true, "#FFFFFF", "TEXT")]
        [InlineData("sign-arrow", true, false, "#FFCC00", null)]
        [InlineData("sign-text", true, true, "#FFFFFF", null)]
        [InlineData("float-arrow", false, false, "#FFCC00", null)]
        [InlineData("float-text", false, true, "#FFFFFF", "TEXT")]
        [InlineData("cone", true, false, "#FF6A00", null)]
        [InlineData("block", true, false, "#3A7BFF", null)]
        [InlineData("light-strip", false, false, "#40E0FF", null)]
        public void Traits(string name, bool solid, bool hasText, string color, string text)
        {
            Assert.True(AssetIds.TryGet("asset/" + name, out var info));
            Assert.Equal("asset/" + name, info.Id);
            Assert.False(string.IsNullOrWhiteSpace(info.DisplayName));
            Assert.Equal(solid, info.Solid);
            Assert.Equal(hasText, info.HasText);
            Assert.Equal(color, info.DefaultColor);
            Assert.Equal(text, info.DefaultText);
        }

        [Fact]
        public void Ids_AreTwelveUnique_AndUnknownIsNotFound()
        {
            Assert.Equal(12, AssetIds.All.Select(a => a.Id).Distinct().Count());
            Assert.Equal(12, AssetIds.All.Count);
            Assert.True(AssetIds.IsAsset("asset/nope"));
            Assert.False(AssetIds.IsAsset("obstacle/cone"));
            Assert.False(AssetIds.IsAsset(null));
            Assert.False(AssetIds.TryGet("asset/nope", out _));
            Assert.False(AssetIds.TryGet(null, out _));
        }

        [Theory]
        [InlineData("#00FF00", true)]
        [InlineData("#a1b2c3", true)]
        [InlineData("green", false)]
        [InlineData("00FF00", false)]
        [InlineData("#00FF0", false)]
        [InlineData("#00FF000", false)]
        [InlineData("#00GG00", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsColor_TakesOnlyHashRrggbb(string color, bool ok) => Assert.Equal(ok, AssetIds.IsColor(color));

        [Theory]
        [InlineData("GO <b>", "GO <b>")]
        [InlineData("a\r\nb\tc\u2028d", "abcd")]
        [InlineData("\n", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        [InlineData("   ", null)]
        [InlineData(" \u00a0\u3000 ", null)]
        [InlineData(" GO ", " GO ")]
        public void CleanText_MakesTypedTextValid(string typed, string expected) => Assert.Equal(expected, AssetIds.CleanText(typed));

        [Fact]
        public void CleanText_CutsAtTheLimit() => Assert.Equal(64, AssetIds.CleanText(new string('a', 100)).Length);

        [Fact]
        public void LabelFlips_FlatText_OnlyWhenMirroredInItsXzPlane()
        {
            Assert.False(Flips("flat-text", 1, 1, 1));
            Assert.True(Flips("flat-text", -1, 1, 1));
            Assert.False(Flips("flat-text", 1, -1, 1));
            Assert.True(Flips("flat-text", 1, 1, -1));
            Assert.False(Flips("flat-text", -1, 1, -1));
        }

        [Theory]
        [InlineData("float-text")]
        [InlineData("sign-text")]
        public void LabelFlips_UprightText_OnAnOddNumberOfMirrors(string name)
        {
            Assert.False(Flips(name, 1, 1, 1));
            Assert.True(Flips(name, -1, 1, 1));
            Assert.True(Flips(name, 1, -1, 1));
            Assert.True(Flips(name, 1, 1, -1));
            Assert.False(Flips(name, -1, -1, 1));
            Assert.True(Flips(name, -2, -1, -1));
        }

        [Fact]
        public void LabelFlips_NotWithoutAScale()
        {
            Assert.False(AssetIds.FlipsLabel("asset/flat-text", null));
            Assert.False(AssetIds.FlipsLabel("asset/flat-text", new[] { -1f }));
        }

        private static bool Flips(string name, float x, float y, float z) => AssetIds.FlipsLabel("asset/" + name, new[] { x, y, z });

        [Fact]
        public void ForLog_StripsControlCharacters_AndTruncates()
        {
            Assert.Equal("redx", AssetIds.ForLog("red\r\n\u001b\u2028x"));
            Assert.Equal(new string('a', 32), AssetIds.ForLog(new string('a', 1000)));
            Assert.Equal("", AssetIds.ForLog(null));
        }

        [Fact]
        public void RoundTrip_KeepsTextAndColor()
        {
            var doc = Doc(Asset("sign-text", "<b>GO</b>", "#112233"), Asset("cone"));
            var json = MapSerializer.Save(doc);
            var back = MapSerializer.Load(json);
            Assert.Equal("<b>GO</b>", back.Pieces[0].Text);
            Assert.Equal("#112233", back.Pieces[0].Color);
            Assert.Null(back.Pieces[1].Text);
            Assert.Null(back.Pieces[1].Color);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"text\""));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"color\""));
        }

        [Fact]
        public void Save_IsVersion4_OnlyWithAssetPieces()
        {
            var doc = Doc(Asset("cone"));
            MapSerializer.Save(doc);
            Assert.Equal(4, doc.FormatVersion);
            Assert.Equal(4, MapSerializer.Load(MapSerializer.Save(doc)).FormatVersion);

            doc.Pieces[0] = new PieceRef { Piece = "obstacle/a" };
            MapSerializer.Save(doc);
            Assert.Equal(1, doc.FormatVersion);

            doc.Pieces[0].EdgeSurface = "Ice";
            MapSerializer.Save(doc);
            Assert.Equal(3, doc.FormatVersion);
        }

        [Fact]
        public void Validator_AcceptsAssetPieceId()
        {
            var r = MapValidator.Validate(Doc(Asset("cone")));
            Assert.True(r.IsValid, string.Join("; ", r.Issues));
            Assert.False(MapValidator.Validate(Doc(Asset("a/b"))).IsValid);
            Assert.False(MapValidator.Validate(Doc(Asset(""))).IsValid);
        }

        [Fact]
        public void Validator_RejectsText_Over64_OrControlChars()
        {
            Assert.Equal(64, MapValidator.MaxPieceTextLength);
            Assert.True(MapValidator.Validate(Doc(Asset("sign-text", new string('a', 64)))).IsValid);
            foreach (var bad in new[] { new string('a', 65), "a\nb", "a\u2028b" })
            {
                var issue = Assert.Single(MapValidator.Validate(Doc(Asset("sign-text", bad))).Issues);
                Assert.True(issue.IsError);
                Assert.Equal("pieces[0].text", issue.Path);
            }
        }

        [Fact]
        public void LayoutHash_IgnoresNonSolidAssets_AndTextAndColor()
        {
            var road = new PieceRef { Piece = "obstacle/a" };
            var plain = LayoutHash.Of(Doc(road, Asset("cone")));
            var arrow = Asset("flat-arrow-left");
            Assert.Equal(plain, LayoutHash.Of(Doc(road, arrow, Asset("cone"))));
            arrow.Pos = new[] { 5f, 0f, 0f };
            Assert.Equal(plain, LayoutHash.Of(Doc(arrow, road, Asset("cone", "x", "#000000"))));
        }

        [Fact]
        public void LayoutHash_CountsSolidAssets()
        {
            var cone = Asset("cone");
            var doc = Doc(cone);
            var before = LayoutHash.Of(doc);
            Assert.NotEqual(LayoutHash.Of(Doc()), before);
            cone.Pos = new[] { 1f, 0f, 0f };
            Assert.NotEqual(before, LayoutHash.Of(doc));
        }

        [Fact]
        public void Copies_KeepTextAndColor()
        {
            var s = new EditSession(Doc(Asset("sign-text", "GO", "#112233")), () => 0);
            s.Selection.Set(0);
            Assert.True(s.Copy());
            s.Execute(new Paste(s.Clipboard, new Vec3(1f, 0f, 0f)));
            s.Execute(new AddPiece(s.Doc.Pieces[0], null));
            Assert.Equal(3, s.Doc.Pieces.Count);
            Assert.All(s.Doc.Pieces, p =>
            {
                Assert.Equal("GO", p.Text);
                Assert.Equal("#112233", p.Color);
            });
        }

        [Fact]
        public void SetStyle_ChangesAll_UndoRestoresEach()
        {
            var s = new EditSession(Doc(Asset("sign-text", "A", "#111111"), Asset("cone"), Asset("flat-text", "B")), () => 0);
            var changes = new List<EditChange>();
            s.Changed += changes.Add;
            string[] Texts() => s.Doc.Pieces.Select(p => p.Text).ToArray();
            string[] Colors() => s.Doc.Pieces.Select(p => p.Color).ToArray();

            s.Execute(new SetStyle(new[] { 2, 0 }, p => p.Text + "!", p => "#222222"));
            Assert.Equal(new[] { "A!", null, "B!" }, Texts());
            Assert.Equal(new[] { "#222222", null, "#222222" }, Colors());
            var change = Assert.Single(changes);
            Assert.Equal(EditChangeKind.Updated, change.Kind);
            Assert.Equal(new[] { 0, 2 }, change.Indexes);

            Assert.True(s.Undo());
            Assert.Equal(new[] { "A", null, "B" }, Texts());
            Assert.Equal(new[] { "#111111", null, null }, Colors());
            Assert.True(s.Redo());
            Assert.Equal(new[] { "A!", null, "B!" }, Texts());

            s.Execute(new SetStyle(new[] { 0 }, null, p => null));
            Assert.Equal("A!", s.Doc.Pieces[0].Text);
            Assert.Null(s.Doc.Pieces[0].Color);
        }

        [Fact]
        public void SetStyle_NoDifference_IsNotRecorded()
        {
            var s = new EditSession(Doc(Asset("sign-text", "A")), () => 0);
            s.Execute(new SetStyle(new[] { 0 }, p => "A", null));
            Assert.False(s.Dirty);
            Assert.False(s.Undo());
        }
    }
}
