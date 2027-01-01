using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using MapMaker.Format.Catalog;

namespace MapMaker.Format
{
    public class ValidationIssue
    {
        /// <summary>JSON path of the offending value, e.g. <c>pieces[0].pos</c>.</summary>
        public string Path { get; set; }
        public string Message { get; set; }
        public bool IsError { get; set; }

        public override string ToString() => (IsError ? "error" : "warning") + " " + Path + ": " + Message;
    }

    public class ValidationResult
    {
        public List<ValidationIssue> Issues { get; } = new List<ValidationIssue>();
        public bool IsValid => !Issues.Any(i => i.IsError);
    }

    /// <summary>Checks a deserialized (untrusted) <see cref="MapDocument"/>. Never throws.</summary>
    public static class MapValidator
    {
        private static readonly Regex IdRegex = new Regex(@"\A[a-z0-9_.\-]{3,64}\z", RegexOptions.CultureInvariant);
        /// <summary>Longest accepted piece id.</summary>
        public const int MaxPieceIdLength = 256;
        public const int MaxLaps = 10;
        public const int MaxDescriptionLength = 200;
        public const int MaxPieceTextLength = 64;
        // No control characters, at most MaxPieceIdLength chars (the lookahead), then one of the id forms.
        private static readonly Regex PieceRegex = new Regex(@"\A(?=\P{Cc}{1," + MaxPieceIdLength + @"}\z)(?:tile/[^/]+/[^/]+/[^/]+/[^/]+|biome/[^/]+/.+|obstacle/[^/]+|asset/[^/]+|[^/]+/(tile|prop)/.+)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        private static readonly Regex TintRegex = new Regex(@"\A#[0-9a-fA-F]{6}\z", RegexOptions.CultureInvariant);
        private const float MinQuatSqrLen = 1e-6f;

        /// <summary>True for an id the validator accepts: 3-64 characters of a-z, 0-9, '_', '.', '-'.</summary>
        public static bool IsValidId(string id) => id != null && IdRegex.IsMatch(id);

        public static ValidationResult Validate(MapDocument doc, Func<string, bool> hostExists = null)
        {
            var r = new ValidationResult();
            if (doc == null)
            {
                Add(r, "", "Map document is missing.", true);
                return r;
            }

            if (string.IsNullOrEmpty(doc.Id))
                Add(r, "id", "Id is required.", true);
            else if (!IdRegex.IsMatch(doc.Id))
                Add(r, "id", "Id must be 3-64 characters of a-z, 0-9, '_', '.', '-'.", true);

            if (string.IsNullOrWhiteSpace(doc.Host))
                Add(r, "host", "Host level is required.", true);
            else if (hostExists != null)
            {
                bool exists;
                try { exists = hostExists(doc.Host); }
                catch { exists = false; }
                if (!exists) Add(r, "host", "Unknown host level '" + doc.Host + "'.", true);
            }

            if (doc.Difficulty < 1 || doc.Difficulty > 5)
                Add(r, "difficulty", "Difficulty should be between 1 and 5.", false);

            if (!IsFinite(doc.DeathDepth))
                Add(r, "deathDepth", "Death depth must be a finite number.", true);

            if (doc.Description != null && doc.Description.Length > MaxDescriptionLength)
                Add(r, "description", "Description must be at most " + MaxDescriptionLength + " characters.", true);

            if (doc.Laps < 1 || doc.Laps > MaxLaps)
                Add(r, "laps", "Laps must be between 1 and " + MaxLaps + ".", true);
            else if (doc.Laps > 1 && !(doc.Pieces?.Any(p => p != null && ObstacleIds.IsObstacle(p.Piece) && ObstacleIds.IsCheckpoint(p.Piece)) ?? false))
                Add(r, "laps", "More than 1 lap needs at least one checkpoint.", true);

            if (doc.Pieces == null)
                Add(r, "pieces", "Pieces list is missing.", true);
            else
                for (int i = 0; i < doc.Pieces.Count; i++)
                    ValidatePiece(r, doc.Pieces[i], "pieces[" + i + "]");

            if (doc.Surfaces != null)
                ValidateSurfaces(r, doc.Surfaces);

            var m = doc.Markers;
            if (m == null)
            {
                Add(r, "markers", "Markers are missing.", true);
                return r;
            }

            if (m.Start == null) Add(r, "markers.start", "Start marker is required.", true);
            else ValidatePose(r, m.Start, "markers.start");

            if (m.Finish == null) Add(r, "markers.finish", "Finish marker is required.", true);
            else ValidatePose(r, m.Finish, "markers.finish");

            if (m.Podium != null) ValidatePose(r, m.Podium, "markers.podium"); // optional

            if (m.Checkpoints != null)
                for (int i = 0; i < m.Checkpoints.Count; i++)
                {
                    string p = "markers.checkpoints[" + i + "]";
                    if (m.Checkpoints[i] == null) Add(r, p, "Checkpoint is null.", true);
                    else ValidatePose(r, m.Checkpoints[i], p);
                }

            return r;
        }

        private static void ValidatePiece(ValidationResult r, PieceRef piece, string path)
        {
            if (piece == null)
            {
                Add(r, path, "Piece entry is null.", true);
                return;
            }
            if (string.IsNullOrEmpty(piece.Piece) || !PieceRegex.IsMatch(piece.Piece))
                Add(r, path + ".piece", "Piece id must look like tile/<mesh>/<scale>/<usage>/<level>, biome/<prefab>/<path>, obstacle/<name>, asset/<name> or (legacy) <level>/(tile|prop)/<key>, at most 256 characters, no control characters.", true);

            if (piece.Text != null && (piece.Text.Length > MaxPieceTextLength ||
                                       piece.Text.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029')))
                Add(r, path + ".text", "Text must be one line of at most " + MaxPieceTextLength + " characters, no control characters.", true);

            CheckPos(r, piece.Pos, path + ".pos");
            CheckRot(r, piece.Rot, path + ".rot");

            string sp = path + ".scale";
            if (piece.Scale == null || piece.Scale.Length != 3)
                Add(r, sp, "Scale must have 3 elements.", true);
            else if (!piece.Scale.All(IsFinite))
                Add(r, sp, "Scale contains NaN or Infinity.", true);
            else if (piece.Scale.Any(s => s == 0f))
                Add(r, sp, "Scale components must be non-zero.", true);
        }

        internal static void ValidateSurfaces(ValidationResult r, List<SurfacePreset> surfaces)
        {
            if (surfaces.Count > SurfacePreset.MaxPerMap)
                Add(r, "surfaces", "A map can have at most " + SurfacePreset.MaxPerMap + " surfaces.", true);

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < surfaces.Count; i++)
            {
                var s = surfaces[i];
                string path = "surfaces[" + i + "]";
                if (s == null)
                {
                    Add(r, path, "Surface entry is null.", true);
                    continue;
                }
                if (!IsValidSurfaceName(s.Name))
                    Add(r, path + ".name", "Surface name must be 1-" + SurfacePreset.MaxNameLength + " characters, with no space at either end, no control or invisible characters, no '<' or '>'.", true);
                else if (!names.Add(s.Name))
                    Add(r, path + ".name", "Another surface is already named '" + s.Name + "'.", true);
                if (string.IsNullOrWhiteSpace(s.Base))
                    Add(r, path + ".base", "Surface needs a base surface.", true);
                else if (SurfacePreset.IsBaseTooLongOrControl(s.Base))
                    Add(r, path + ".base", "Base must be at most " + SurfacePreset.MaxBaseLength + " characters, no control characters.", true);
                if (s.Tint == null || !TintRegex.IsMatch(s.Tint))
                    Add(r, path + ".tint", "Tint must look like #RRGGBB.", true);
            }
        }

        // Names are shown to other players: nothing invisible, direction-changing or read as rich text.
        private static bool IsValidSurfaceName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > SurfacePreset.MaxNameLength || name != name.Trim())
                return false;
            for (int i = 0; i < name.Length; i++)
                if (char.IsControl(name[i]) || name[i] == '<' || name[i] == '>' ||
                    CharUnicodeInfo.GetUnicodeCategory(name, i) == UnicodeCategory.Format)
                    return false;
            return true;
        }

        private static void ValidatePose(ValidationResult r, Pose pose, string path)
        {
            CheckPos(r, pose.Pos, path + ".pos");
            CheckRot(r, pose.Rot, path + ".rot");
        }

        private static void CheckPos(ValidationResult r, float[] pos, string path)
        {
            if (pos == null || pos.Length != 3)
                Add(r, path, "Position must have 3 elements.", true);
            else if (!pos.All(IsFinite))
                Add(r, path, "Position contains NaN or Infinity.", true);
        }

        private static void CheckRot(ValidationResult r, float[] rot, string path)
        {
            if (rot == null || rot.Length != 4)
                Add(r, path, "Rotation must have 4 elements.", true);
            else if (!rot.All(IsFinite))
                Add(r, path, "Rotation contains NaN or Infinity.", true);
            else
            {
                double sq = 0;
                foreach (var c in rot) sq += (double)c * c;
                if (sq < MinQuatSqrLen)
                    Add(r, path, "Rotation quaternion has zero length.", true);
            }
        }

        private static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        private static void Add(ValidationResult r, string path, string message, bool isError) =>
            r.Issues.Add(new ValidationIssue { Path = path, Message = message, IsError = isError });
    }
}
