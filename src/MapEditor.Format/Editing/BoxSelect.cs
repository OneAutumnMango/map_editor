using System;

namespace MapEditor.Format.Editing
{
    /// <summary>The screen rectangle of a box select (pixels; corners in any order).</summary>
    public static class BoxSelect
    {
        /// <summary>A press that moves less than this is a click.</summary>
        public const float DragPixels = 6f;

        public static bool IsDrag(float ax, float ay, float bx, float by) =>
            (bx - ax) * (bx - ax) + (by - ay) * (by - ay) >= DragPixels * DragPixels;

        public static bool Contains(float ax, float ay, float bx, float by, float px, float py) =>
            px >= Math.Min(ax, bx) && px <= Math.Max(ax, bx) && py >= Math.Min(ay, by) && py <= Math.Max(ay, by);
    }
}
