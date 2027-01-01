using System;
using System.IO;
using MapMaker.Format.Catalog;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace MapMaker.Format
{
    /// <summary>
    /// Reads and writes <c>*.ssmap.json</c>. Treats input as untrusted.
    /// Parsing is lenient (Newtonsoft's reader): trailing commas, comments and any content after the root
    /// object are accepted, so hand-edited files rarely fail on stray punctuation.
    /// </summary>
    public static class MapSerializer
    {
        public const int SupportedFormatVersion = 4;
        public const int MaxPieces = 20000;
        private const int MaxJsonDepth = 64;

        private static JsonSerializerSettings CreateSettings() => new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            MissingMemberHandling = MissingMemberHandling.Ignore,
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.Indented,
            MaxDepth = MaxJsonDepth,
        };

        public static MapDocument Load(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new MapFormatException("Map file is empty.");

            json = json.TrimStart('\uFEFF');

            try
            {
                JObject root;
                using (var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = MaxJsonDepth, DateParseHandling = DateParseHandling.None })
                {
                    JToken token = JToken.ReadFrom(reader);
                    root = token as JObject;
                    if (root == null)
                        throw new MapFormatException("Map file must contain a JSON object at the top level.");
                }

                // Version first: a newer file may have a shape we cannot deserialize.
                int version = 0;
                JToken versionToken = root["formatVersion"];
                if (versionToken is JValue v && versionToken.Type == JTokenType.Integer)
                {
                    if (v.Value is long l)
                        version = (int)Math.Min(Math.Max(l, int.MinValue), int.MaxValue);
                    else
                        version = int.MaxValue; // too big for long (BigInteger): treat as unsupported future version
                }
                if (version > SupportedFormatVersion)
                    throw new MapFormatException(
                        "Unsupported formatVersion " + version + " (this build supports up to " + SupportedFormatVersion + "). Update the map maker.",
                        "formatVersion");
                if (version < 1)
                    throw new MapFormatException("Missing or invalid formatVersion.", "formatVersion");

                if (root["pieces"] is JArray pieceArray && pieceArray.Count > MaxPieces)
                    throw new MapFormatException(
                        "Map has " + pieceArray.Count + " pieces; the limit is " + MaxPieces + ".", "pieces");

                var doc = root.ToObject<MapDocument>(JsonSerializer.Create(CreateSettings()));
                if (doc == null)
                    throw new MapFormatException("Map file is empty.");

                Normalize(doc);
                Validate(doc);
                return doc;
            }
            catch (MapFormatException)
            {
                throw;
            }
            catch (JsonReaderException ex)
            {
                throw new MapFormatException("Invalid JSON: " + ex.Message, ex.Path, ex);
            }
            catch (JsonSerializationException ex)
            {
                throw new MapFormatException("Invalid map data: " + ex.Message, ex.Path, ex);
            }
            catch (JsonException ex)
            {
                throw new MapFormatException("Invalid map file: " + ex.Message, null, ex);
            }
            catch (Exception ex) when (!(ex is MapFormatException))
            {
                throw new MapFormatException("Invalid map file: " + ex.Message, null, ex);
            }
        }

        public static string Save(MapDocument doc)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            // The lowest version that can hold the map, so older builds still open maps without the newer features.
            doc.FormatVersion = doc.Pieces != null && doc.Pieces.Exists(p => AssetIds.IsAsset(p?.Piece)) ? 4
                : doc.Pieces != null && doc.Pieces.Exists(p => !string.IsNullOrEmpty(p?.EdgeSurface)) ? 3
                : doc.ShouldSerializeSurfaces() ? 2 : 1;
            return JsonConvert.SerializeObject(doc, CreateSettings());
        }

        // Explicit JSON nulls leave collections null; give consumers non-null collections.
        private static void Normalize(MapDocument doc)
        {
            if (doc.Pieces == null) doc.Pieces = new System.Collections.Generic.List<PieceRef>();
            if (doc.Markers == null) doc.Markers = new Markers();
            if (doc.Markers.Checkpoints == null) doc.Markers.Checkpoints = new System.Collections.Generic.List<Pose>();
            if (doc.Surfaces == null) doc.Surfaces = new System.Collections.Generic.List<SurfacePreset>();
            foreach (var s in doc.Surfaces)
            {
                if (s == null) continue;
                s.Acceleration = Clamp(s.Acceleration, 0f, 5f);
                s.Friction = Clamp(s.Friction, 0f, 1f);
                s.Grip = Clamp(s.Grip, 0f, 3f);
                s.DriftFriction = Clamp(s.DriftFriction, 0f, 5f);
                s.Slowdown = Clamp(s.Slowdown, 0f, 3f);
                s.Magnet = Clamp(s.Magnet, 0f, 3f);
                s.MagnetGrab = Clamp(s.MagnetGrab, 0.5f, 5f);
                s.MagnetRelease = Clamp(s.MagnetRelease, 0f, 1f);
                s.MagmaTime = Clamp(s.MagmaTime, SurfacePreset.MinMagmaTime, SurfacePreset.MaxMagmaTime);
            }
        }

        // NaN and Infinity pass through so that Validate can reject them.
        private static float Clamp(float v, float min, float max) =>
            float.IsNaN(v) || float.IsInfinity(v) ? v : Math.Min(Math.Max(v, min), max);

        private static float? Clamp(float? v, float min, float max) =>
            v.HasValue ? Clamp(v.Value, min, max) : (float?)null;

        private static void CheckFinite(float? v, string path)
        {
            if (v.HasValue && (float.IsNaN(v.Value) || float.IsInfinity(v.Value)))
                throw new MapFormatException("Values must be finite numbers.", path);
        }

        private static void Validate(MapDocument doc)
        {
            for (int i = 0; i < doc.Pieces.Count; i++)
            {
                var p = doc.Pieces[i];
                string path = "pieces[" + i + "]";
                if (p == null) throw new MapFormatException("Piece entry is null.", path);
                CheckArray(p.Pos, 3, path + ".pos");
                CheckArray(p.Rot, 4, path + ".rot");
                CheckArray(p.Scale, 3, path + ".scale");
            }

            CheckPose(doc.Markers.Start, "markers.start", allowNull: true);
            CheckPose(doc.Markers.Finish, "markers.finish", allowNull: true);
            CheckPose(doc.Markers.Podium, "markers.podium", allowNull: true);
            for (int i = 0; i < doc.Markers.Checkpoints.Count; i++)
                CheckPose(doc.Markers.Checkpoints[i], "markers.checkpoints[" + i + "]", allowNull: false);

            if (float.IsNaN(doc.DeathDepth) || float.IsInfinity(doc.DeathDepth))
                throw new MapFormatException("deathDepth must be a finite number.", "deathDepth");

            // Checked here, not on the raw JSON, because property names match ignoring case.
            if (doc.Surfaces.Count > SurfacePreset.MaxPerMap)
                throw new MapFormatException(
                    "Map has " + doc.Surfaces.Count + " surfaces; the limit is " + SurfacePreset.MaxPerMap + ".", "surfaces");

            for (int i = 0; i < doc.Surfaces.Count; i++)
            {
                var s = doc.Surfaces[i];
                string path = "surfaces[" + i + "]";
                if (s == null) throw new MapFormatException("Surface entry is null.", path);
                if (SurfacePreset.IsBaseTooLongOrControl(s.Base))
                    throw new MapFormatException(
                        "Base must be at most " + SurfacePreset.MaxBaseLength + " characters, no control characters.", path + ".base");
                CheckFinite(s.Acceleration, path + ".acceleration");
                CheckFinite(s.Friction, path + ".friction");
                CheckFinite(s.Grip, path + ".grip");
                CheckFinite(s.DriftFriction, path + ".driftFriction");
                CheckFinite(s.Slowdown, path + ".slowdown");
                CheckFinite(s.Magnet, path + ".magnet");
                CheckFinite(s.MagnetGrab, path + ".magnetGrab");
                CheckFinite(s.MagnetRelease, path + ".magnetRelease");
                CheckFinite(s.MagmaTime, path + ".magmaTime");
            }
        }

        private static void CheckPose(Pose pose, string path, bool allowNull)
        {
            if (pose == null)
            {
                if (allowNull) return; // missing markers are a validator concern, not a format one
                throw new MapFormatException("Pose entry is null.", path);
            }
            CheckArray(pose.Pos, 3, path + ".pos");
            CheckArray(pose.Rot, 4, path + ".rot");
        }

        private static void CheckArray(float[] values, int length, string path)
        {
            if (values == null || values.Length != length)
                throw new MapFormatException(
                    "Expected an array of " + length + " numbers but found " + (values == null ? "null" : values.Length.ToString()) + ".", path);
            foreach (float v in values)
            {
                if (float.IsNaN(v) || float.IsInfinity(v))
                    throw new MapFormatException("Values must be finite numbers.", path);
            }
        }
    }
}
