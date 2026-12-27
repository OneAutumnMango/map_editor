using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using MapEditor.Format.Export;
using MapEditor.Format.Records;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class ExportTests : IDisposable
    {
        private const string Pack = "SlipSkid_Modding-BepInExPack_SlipSkid-6.0.697";
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mapeditor-export-" + Guid.NewGuid().ToString("N"));

        public ExportTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private static MapDocument Doc() => new MapDocument
        {
            Id = "my-track", Name = "My Track!", Author = "me", Version = "1.2.3", Host = "level", Difficulty = 1,
            Description = "fast",
            Pieces = new List<PieceRef> { new PieceRef { Piece = "tile/a/b/c/d" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
        };

        private static byte[] Png => Encoding.ASCII.GetBytes("123456789");

        private string MapFile(MapDocument d)
        {
            var path = Path.Combine(_dir, "file-name.ssmap.json");
            File.WriteAllText(path, MapSerializer.Save(d));
            return path;
        }

        private string Zip => Path.Combine(_dir, "export", "x.zip");

        [Theory]
        [InlineData("My Track!", "My_Track")]
        [InlineData("  a__b -- c ", "a_b_c")]
        [InlineData("../..\\evil", "evil")]
        [InlineData("Über 2", "ber_2")]
        public void PackageName_ReducesTheName(string name, string expected)
        {
            var d = Doc();
            d.Name = name;
            Assert.Equal(expected, ThunderstorePackage.PackageName(d));
        }

        [Fact]
        public void PackageName_FallsBackToTheId()
        {
            var d = Doc();
            d.Name = "!!! ???";
            Assert.Equal("my_track", ThunderstorePackage.PackageName(d));
            d.Id = "___";
            Assert.Throws<InvalidOperationException>(() => ThunderstorePackage.PackageName(d));
        }

        [Theory]
        [InlineData("1.0")]
        [InlineData("1.0.0.0")]
        [InlineData("v1.0.0")]
        [InlineData("1.0.0\n")]
        [InlineData("1.0.0/../..")]
        [InlineData(null)]
        public void Version_MustBeThreeNumbers(string version)
        {
            var d = Doc();
            d.Version = version;
            Assert.Throws<InvalidOperationException>(() => ThunderstorePackage.Manifest(d, ""));
            Assert.Throws<InvalidOperationException>(() => ThunderstorePackage.ZipName(d));
        }

        [Fact]
        public void ZipName_IsNameAndVersion() => Assert.Equal("My_Track-1.2.3.zip", ThunderstorePackage.ZipName(Doc()));

        [Fact]
        public void Manifest_HasTheThunderstoreFields()
        {
            var m = JObject.Parse(ThunderstorePackage.Manifest(Doc(), ""));
            Assert.Equal("My_Track", (string)m["name"]);
            Assert.Equal("1.2.3", (string)m["version_number"]);
            Assert.Equal("", (string)m["website_url"]);
            Assert.Equal("fast", (string)m["description"]);
            Assert.Equal(new[] { Pack }, m["dependencies"].Select(x => (string)x));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("   ")]
        public void Manifest_DefaultDescription(string description)
        {
            var d = Doc();
            d.Description = description;
            Assert.Equal("A MapEditor map", (string)JObject.Parse(ThunderstorePackage.Manifest(d, null))["description"]);
        }

        [Fact]
        public void Manifest_CutsTheDescriptionTo250()
        {
            var d = Doc();
            d.Description = new string('x', 300);
            Assert.Equal(new string('x', 250), (string)JObject.Parse(ThunderstorePackage.Manifest(d, ""))["description"]);
        }

        [Fact]
        public void Manifest_AddsTheModDependency()
        {
            var m = JObject.Parse(ThunderstorePackage.Manifest(Doc(), " Me-MapEditor-0.5.0 "));
            Assert.Equal(new[] { Pack, "Me-MapEditor-0.5.0" }, m["dependencies"].Select(x => (string)x));
        }

        [Fact]
        public void Manifest_RefusesABadModDependency() =>
            Assert.Throws<InvalidOperationException>(() => ThunderstorePackage.Manifest(Doc(), "MapEditor"));

        private static string Text(ZipArchiveEntry e)
        {
            using (var r = new StreamReader(e.Open(), Encoding.UTF8)) return r.ReadToEnd();
        }

        [Fact]
        public void Write_WritesExactlyTheSpecEntries()
        {
            var d = Doc();
            var mapFile = MapFile(d);
            File.WriteAllText(Path.Combine(_dir, "file-name-00000000.author.ghost"), "stale");
            File.WriteAllText(Path.Combine(_dir, "other.ssmap.json"), "other");

            ThunderstorePackage.Write(Zip, d, mapFile, Png, "");

            using (var zip = ZipFile.OpenRead(Zip))
            {
                Assert.Equal(new[] { "README.md", "icon.png", "manifest.json", "plugins/maps/my-track.ssmap.json" },
                    zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal));
                Assert.Equal(0xCBF43926u, zip.GetEntry("icon.png").Crc32); // the CRC-32 check value
                Assert.All(zip.Entries, e => Assert.Equal(e.Length, e.CompressedLength));
                Assert.Equal("123456789", Text(zip.GetEntry("icon.png")));
                Assert.Equal(ThunderstorePackage.Manifest(d, ""), Text(zip.GetEntry("manifest.json")));
                Assert.Equal(MapSerializer.Save(d), Text(zip.GetEntry("plugins/maps/my-track.ssmap.json")));
                Assert.Contains("My Track!", Text(zip.GetEntry("README.md")));
            }
            Assert.Equal(new[] { Zip }, Directory.GetFiles(Path.GetDirectoryName(Zip)));
        }

        [Fact]
        public void Write_IncludesTheCurrentAuthorGhost_AndReplacesAnOldZip()
        {
            var d = Doc();
            var mapFile = MapFile(d);
            ThunderstorePackage.Write(Zip, d, mapFile, Png, "");
            File.WriteAllText(RecordPaths.Author(mapFile, d), "ghost");

            ThunderstorePackage.Write(Zip, d, mapFile, Png, "");

            using (var zip = ZipFile.OpenRead(Zip))
            {
                Assert.Equal(5, zip.Entries.Count);
                // Named after the packaged map file, so the game finds it next to it.
                var name = RecordPaths.Author("plugins/maps/my-track.ssmap.json", d);
                Assert.Equal("ghost", Text(zip.GetEntry(name)));
            }
        }

        public static IEnumerable<object[]> Refusals()
        {
            Action<MapDocument>[] changes =
            {
                d => d.Markers.Finish = null,
                d => d.Markers.Start = null,
                d => d.Id = "../evil",
                d => d.Id = "con",
                d => d.Version = "1.0",
            };
            return changes.Select(c => new object[] { c });
        }

        [Theory]
        [MemberData(nameof(Refusals))]
        public void Write_RefusesAndWritesNothing(Action<MapDocument> change)
        {
            var mapFile = MapFile(Doc());
            var d = Doc();
            change(d);
            var e = Assert.Throws<InvalidOperationException>(() => ThunderstorePackage.Write(Zip, d, mapFile, Png, ""));
            Assert.NotEmpty(e.Message);
            Assert.False(Directory.Exists(Path.GetDirectoryName(Zip)));
        }

        [Fact]
        public void Write_RefusesAMissingMapFile() =>
            Assert.Throws<InvalidOperationException>(() =>
                ThunderstorePackage.Write(Zip, Doc(), Path.Combine(_dir, "no.ssmap.json"), Png, ""));
    }
}
