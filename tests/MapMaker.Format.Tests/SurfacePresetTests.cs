using System.Collections.Generic;
using System.Linq;
using MapMaker.Format.Records;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class SurfacePresetTests
    {
        private static MapDocument Doc() => new MapDocument
        {
            Id = "a.b", Name = "n", Author = "a", Version = "1", Host = "level", Difficulty = 1,
            Pieces = new List<PieceRef>
            {
                new PieceRef { Piece = "obstacle/a", Surface = "Asphalt" },
                new PieceRef { Piece = "obstacle/b" },
            },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
        };

        private static SurfacePreset Preset(string name = "Magnet")
        {
            var p = SurfacePreset.BuiltInMagnet();
            p.Name = name;
            return p;
        }

        private static MapDocument With(params SurfacePreset[] presets)
        {
            var d = Doc();
            d.Surfaces.AddRange(presets);
            return d;
        }

        [Fact]
        public void Built_in_magnet_has_the_specified_values()
        {
            var p = SurfacePreset.BuiltInMagnet();
            Assert.Equal(("Magnet", "Asphalt", "#B040FF"), (p.Name, p.Base, p.Tint));
            Assert.Equal((1f, 1.5f, 0.25f), (p.Magnet, p.MagnetGrab, p.MagnetRelease));
            Assert.Null(p.Acceleration);
            Assert.Null(p.Friction);
            Assert.Null(p.Grip);
            Assert.Null(p.DriftFriction);
            Assert.Null(p.Bounce);
        }

        [Fact]
        public void Round_trip_keeps_every_field()
        {
            var src = new SurfacePreset
            {
                Name = "Ice", Base = "Asphalt", Tint = "#00ffAA",
                Acceleration = 2f, Friction = null, Grip = 0.5f, DriftFriction = 4f, Bounce = 0.75f,
                Magnet = 2f, MagnetGrab = 3f, MagnetRelease = 0.5f,
            };
            var json = MapSerializer.Save(With(src));
            Assert.Null(JObject.Parse(json)["surfaces"][0]["friction"]);

            var p = Assert.Single(MapSerializer.Load(json).Surfaces);
            Assert.Equal(("Ice", "Asphalt", "#00ffAA"), (p.Name, p.Base, p.Tint));
            Assert.Equal((2f, (float?)null, 0.5f, 4f, 0.75f),
                (p.Acceleration.Value, p.Friction, p.Grip.Value, p.DriftFriction.Value, p.Bounce.Value));
            Assert.Equal((2f, 3f, 0.5f), (p.Magnet, p.MagnetGrab, p.MagnetRelease));
        }

        [Fact]
        public void Clone_is_an_independent_copy()
        {
            var a = Preset();
            a.Friction = 0.5f;
            var b = a.Clone();
            b.Name = "other";
            b.Friction = 0.1f;
            Assert.Equal("Magnet", a.Name);
            Assert.Equal(0.5f, a.Friction);
            Assert.Equal(a.Tint, b.Tint);
        }

        [Fact]
        public void FindSurface_ignores_case_and_returns_null_when_absent()
        {
            var d = With(Preset());
            Assert.Same(d.Surfaces[0], d.FindSurface("mAGNET"));
            Assert.Null(d.FindSurface("Ice"));
            Assert.Null(d.FindSurface(null));
        }

        [Fact]
        public void Map_without_presets_saves_version_1_and_no_surfaces_key()
        {
            var d = Doc();
            d.FormatVersion = 2; // e.g. the last preset was just removed
            var root = JObject.Parse(MapSerializer.Save(d));
            Assert.Equal(1, (int)root["formatVersion"]);
            Assert.Null(root["surfaces"]);
        }

        [Fact]
        public void Map_with_presets_saves_version_2()
        {
            var json = MapSerializer.Save(With(Preset()));
            Assert.Equal(2, (int)JObject.Parse(json)["formatVersion"]);
            Assert.Equal(2, MapSerializer.Load(json).FormatVersion);
        }

        [Fact]
        public void Version_3_is_refused()
        {
            var root = JObject.Parse(MapSerializer.Save(Doc()));
            root["formatVersion"] = 3;
            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(root.ToString()));
            Assert.Equal("formatVersion", ex.JsonPath);
        }

        [Fact]
        public void Null_surfaces_loads_as_empty_list()
        {
            var root = JObject.Parse(MapSerializer.Save(Doc()));
            root["surfaces"] = JValue.CreateNull();
            Assert.Empty(MapSerializer.Load(root.ToString()).Surfaces);
        }

        [Fact]
        public void Null_preset_entry_throws_with_path()
        {
            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(MapSerializer.Save(With(Preset(), null))));
            Assert.Equal("surfaces[1]", ex.JsonPath);
        }

        [Fact]
        public void Out_of_range_values_are_clamped()
        {
            var high = Preset();
            high.Acceleration = 9f; high.Friction = 5f; high.Grip = 9f; high.DriftFriction = 9f; high.Bounce = 9f;
            high.Magnet = 9f; high.MagnetGrab = 9f; high.MagnetRelease = 9f;
            var low = Preset("low");
            low.Acceleration = -1f; low.Friction = -1f; low.Grip = -1f; low.DriftFriction = -1f; low.Bounce = -1f;
            low.Magnet = -1f; low.MagnetGrab = 0f; low.MagnetRelease = -1f;

            var s = MapSerializer.Load(MapSerializer.Save(With(high, low))).Surfaces;

            Assert.Equal(new float?[] { 5f, 1f, 3f, 5f, 1f, 3f, 5f, 1f }, Values(s[0]));
            Assert.Equal(new float?[] { 0f, 0f, 0f, 0f, 0f, 0f, 0.5f, 0f }, Values(s[1]));
        }

        private static float?[] Values(SurfacePreset p) => new[]
        {
            p.Acceleration, p.Friction, p.Grip, p.DriftFriction, p.Bounce, p.Magnet, p.MagnetGrab, p.MagnetRelease,
        };

        [Theory]
        [InlineData("magnet", "NaN")]
        [InlineData("magnet", "Infinity")]
        [InlineData("friction", "-Infinity")]
        [InlineData("magnetGrab", "1e300")]
        public void Non_finite_value_throws_with_path(string field, string literal)
        {
            var root = JObject.Parse(MapSerializer.Save(With(Preset())));
            root["surfaces"][0][field] = "@@";
            var json = root.ToString().Replace("\"@@\"", literal);
            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));
            Assert.Equal("surfaces[0]." + field, ex.JsonPath);
        }

        private static string[] Errors(MapDocument d) =>
            MapValidator.Validate(d).Issues.Where(i => i.IsError).Select(i => i.Path).ToArray();

        private static MapDocument WithCount(int n) =>
            With(Enumerable.Range(0, n).Select(i => Preset("p" + i)).ToArray());

        [Fact]
        public void More_than_32_presets_is_an_error()
        {
            Assert.Empty(Errors(WithCount(SurfacePreset.MaxPerMap)));
            Assert.Equal(new[] { "surfaces" }, Errors(WithCount(33)));
        }

        [Fact]
        public void Duplicate_name_ignoring_case_is_an_error() =>
            Assert.Equal(new[] { "surfaces[1].name" }, Errors(With(Preset("Ice"), Preset("iCE"))));

        [Theory]
        [InlineData("name", null)]
        [InlineData("name", "")]
        [InlineData("name", "   ")]
        [InlineData("name", "123456789012345678901234567890123")]
        [InlineData("name", "a\nb")]
        [InlineData("tint", null)]
        [InlineData("tint", "B040FF")]
        [InlineData("tint", "#B040F")]
        [InlineData("tint", "#B040FG")]
        [InlineData("tint", "#B040FF\n")]
        [InlineData("base", null)]
        [InlineData("base", "")]
        public void Empty_name_long_name_control_char_bad_tint_or_missing_base_is_an_error(string field, string value)
        {
            var p = Preset();
            if (field == "name") p.Name = value;
            else if (field == "tint") p.Tint = value;
            else p.Base = value;
            Assert.Equal(new[] { "surfaces[0]." + field }, Errors(With(p)));
        }

        [Fact]
        public void Load_accepts_32_presets_and_a_64_character_base()
        {
            var d = WithCount(SurfacePreset.MaxPerMap);
            d.Surfaces[0].Base = new string('b', 64);
            Assert.Equal(32, MapSerializer.Load(MapSerializer.Save(d)).Surfaces.Count);
            Assert.Empty(Errors(d));
        }

        [Theory]
        [InlineData("surfaces")]
        [InlineData("Surfaces")] // Json.NET matches property names ignoring case
        public void Load_refuses_more_than_32_presets(string key)
        {
            var json = MapSerializer.Save(WithCount(33)).Replace("\"surfaces\"", "\"" + key + "\"");
            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));
            Assert.Equal("surfaces", ex.JsonPath);
        }

        [Theory]
        [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
        [InlineData("As\nphalt")]
        [InlineData("Asphalt\u0000")]
        public void Long_base_or_one_with_control_characters_is_refused(string value)
        {
            var p = Preset();
            p.Base = value;
            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(MapSerializer.Save(With(p))));
            Assert.Equal("surfaces[0].base", ex.JsonPath);
            Assert.Equal(new[] { "surfaces[0].base" }, Errors(With(p)));
        }

        [Theory]
        [InlineData(" Ice")]
        [InlineData("Ice ")]
        [InlineData("Ice\u00a0")]
        [InlineData("I\u202ece")]   // bidi override
        [InlineData("I\u200bce")]   // zero width space
        [InlineData("I\U000E0041ce")] // tag character, outside the BMP
        [InlineData("<b>Ice")]
        [InlineData("a>b")]
        public void Deceptive_or_markup_name_is_an_error(string name) =>
            Assert.Equal(new[] { "surfaces[0].name" }, Errors(With(Preset(name))));

        [Fact]
        public void Inner_space_and_non_ascii_name_is_fine() =>
            Assert.Empty(Errors(With(Preset("Blue ice \u00e9 \U0001F9F2"))));

        // Literal taken from LayoutHash as it was before presets existed.
        [Fact]
        public void Hash_of_map_without_presets_is_unchanged()
        {
            Assert.Equal("a0169e77", LayoutHash.Of(Doc()));
            Assert.Equal("a0169e77", LayoutHash.Of(With(Preset()))); // unused preset
        }

        private static MapDocument Using(SurfacePreset p)
        {
            var d = With(p);
            d.Pieces[0].Surface = p.Name;
            return d;
        }

        [Fact]
        public void Hash_changes_with_a_used_presets_physics_value()
        {
            var changes = new System.Action<SurfacePreset>[]
            {
                p => p.Base = "Ice",
                p => p.Acceleration = 0f,
                p => p.Friction = 0f,
                p => p.Grip = 0f,
                p => p.DriftFriction = 0f,
                p => p.Bounce = 0f,
                p => p.Magnet = 2f,
                p => p.MagnetGrab = 2f,
                p => p.MagnetRelease = 0.5f,
            };
            var hashes = new HashSet<string> { LayoutHash.Of(Using(Preset())) };
            foreach (var change in changes)
            {
                var p = Preset();
                change(p);
                hashes.Add(LayoutHash.Of(Using(p)));
            }
            Assert.Equal(changes.Length + 1, hashes.Count);
        }

        [Fact]
        public void Hash_ignores_name_tint_and_unused_presets()
        {
            var expected = LayoutHash.Of(Using(Preset()));

            var renamed = Preset("Sticky");
            renamed.Tint = "#000000";
            var d = Using(renamed);
            d.Surfaces.Add(Preset("unused"));

            Assert.Equal(expected, LayoutHash.Of(d));
        }
    }
}
