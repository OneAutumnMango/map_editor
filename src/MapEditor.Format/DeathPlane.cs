using System;

namespace MapEditor.Format
{
    /// <summary>Where a built custom map kills a falling car; the host adapter and the editor's view share it.</summary>
    public static class DeathPlane
    {
        public const float MinDepth = 5f;

        /// <summary>|<paramref name="deathDepth"/>| (at least <see cref="MinDepth"/>) below the lowest piece, or below
        /// the start when there are no pieces.</summary>
        public static float Height(float? lowestPieceY, float startY, float deathDepth) =>
            (lowestPieceY ?? startY) - Math.Max(Math.Abs(deathDepth), MinDepth);
    }
}
