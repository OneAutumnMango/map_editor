using System.Collections.Generic;

namespace MapEditor.Building
{
    /// <summary>Outcome of <see cref="MapBuilder.Build(MapEditor.Format.MapDocument, Game.Levels.LevelDefinition, MapEditor.Catalog.IPieceCatalog)"/>.</summary>
    public class BuildReport
    {
        /// <summary>Pieces instantiated (excludes missing ones).</summary>
        public int Spawned;
        /// <summary>Piece ids the catalog did not know (one entry per occurrence).</summary>
        public List<string> MissingPieces = new List<string>();
        public List<string> Warnings = new List<string>();
        /// <summary>False if the build threw or produced nothing; the host level was then restored to stock.</summary>
        public bool Succeeded;
    }
}
