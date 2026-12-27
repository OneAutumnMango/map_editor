using System;

namespace MapEditor.Format.Catalog
{
    /// <summary>Piece ids of game obstacles: <c>obstacle/&lt;ObstacleDescription asset name&gt;</c>.</summary>
    public static class ObstacleIds
    {
        public const string Prefix = "obstacle/";

        public static string For(string name) => Prefix + PieceIds.Segment(name);

        public static bool IsObstacle(string id) => id != null && id.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>True when the id names a checkpoint (contains "checkpoint", ignoring case).</summary>
        public static bool IsCheckpoint(string id) =>
            id != null && id.IndexOf("checkpoint", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
