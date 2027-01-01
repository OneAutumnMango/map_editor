using System;
using System.Collections.Generic;

namespace MapMaker.Format
{
    /// <summary>In-memory form of a <c>*.ssmap.json</c> file (formatVersion 1, 2 with surface presets, 3 with edge surfaces, 4 with assets).</summary>
    public class MapDocument
    {
        public int FormatVersion { get; set; } = 1;
        public string Id { get; set; }
        public string Name { get; set; }
        public string Author { get; set; }
        public string Version { get; set; }
        public string Host { get; set; }
        public string GameBuild { get; set; }
        public int Difficulty { get; set; }
        public bool IsReversible { get; set; }
        public List<PieceRef> Pieces { get; set; } = new List<PieceRef>();
        public Markers Markers { get; set; } = new Markers();
        /// <summary>
        /// Metres below the lowest placed piece at which players die; the sign is ignored (-50 and 50 both mean
        /// 50 m below) and values under 5 m are raised to 5 m. Falls back to the start marker's height when no
        /// piece bounds are known.
        /// </summary>
        public float DeathDepth { get; set; } = -50f;
        /// <summary>Free text, at most <see cref="MapValidator.MaxDescriptionLength"/> characters.</summary>
        public string Description { get; set; } = "";
        /// <summary>1 to <see cref="MapValidator.MaxLaps"/>; more than 1 needs a checkpoint piece.</summary>
        public int Laps { get; set; } = 1;
        /// <summary>Validated author time in milliseconds; 0 = none.</summary>
        public int AuthorTimeMs { get; set; }
        /// <summary>Layout hash the author time was set on.</summary>
        public string AuthorLayout { get; set; } = "";
        /// <summary>The map's own surfaces, at most <see cref="SurfacePreset.MaxPerMap"/>.</summary>
        public List<SurfacePreset> Surfaces { get; set; } = new List<SurfacePreset>();

        /// <summary>The preset of that name (ignoring case), or null.</summary>
        public SurfacePreset FindSurface(string name)
        {
            if (name == null || Surfaces == null) return null;
            foreach (var s in Surfaces)
                if (s != null && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        // Json.NET convention: keeps maps without presets as they were.
        public bool ShouldSerializeSurfaces() => Surfaces != null && Surfaces.Count > 0;
    }

    /// <summary>One placed piece. Piece id is <c>tile/...</c>, <c>biome/...</c>, <c>obstacle/&lt;name&gt;</c>, <c>asset/&lt;name&gt;</c> or (legacy) <c>&lt;level&gt;/(tile|prop)/&lt;key&gt;</c>.</summary>
    public class PieceRef
    {
        public string Piece { get; set; }
        /// <summary>Position, 3 elements (x, y, z).</summary>
        public float[] Pos { get; set; } = new float[] { 0f, 0f, 0f };
        /// <summary>Rotation quaternion, 4 elements (x, y, z, w).</summary>
        public float[] Rot { get; set; } = new float[] { 0f, 0f, 0f, 1f };
        /// <summary>Scale, 3 elements.</summary>
        public float[] Scale { get; set; } = new float[] { 1f, 1f, 1f };
        /// <summary>Optional Surface asset name; null means the piece's own.</summary>
        public string Surface { get; set; }
        /// <summary>Surface of the road's edges (its Border pieces); null means they follow <see cref="Surface"/>.</summary>
        public string EdgeSurface { get; set; }
        /// <summary>Writing on an asset, at most <see cref="MapValidator.MaxPieceTextLength"/> characters on one line; null = none.</summary>
        public string Text { get; set; }
        /// <summary>An asset's colour, <c>#RRGGBB</c>; null = its default.</summary>
        public string Color { get; set; }
    }

    public class Pose
    {
        public float[] Pos { get; set; } = new float[] { 0f, 0f, 0f };
        public float[] Rot { get; set; } = new float[] { 0f, 0f, 0f, 1f };
    }

    public class Markers
    {
        public Pose Start { get; set; }
        public Pose Finish { get; set; }
        public Pose Podium { get; set; }
        public List<Pose> Checkpoints { get; set; } = new List<Pose>();
    }

    /// <summary>Thrown when a map file cannot be parsed or fails structural checks.</summary>
    public class MapFormatException : Exception
    {
        /// <summary>JSON path of the offending value (e.g. <c>pieces[0].pos</c>), or null if unknown.</summary>
        public string JsonPath { get; }

        public MapFormatException(string message, string jsonPath = null, Exception inner = null)
            : base(string.IsNullOrEmpty(jsonPath) ? message : message + " (at " + jsonPath + ")", inner)
        {
            JsonPath = jsonPath;
        }
    }
}
