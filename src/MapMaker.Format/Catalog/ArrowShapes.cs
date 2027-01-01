using System;

namespace MapMaker.Format.Catalog
{
    /// <summary>
    /// Outlines of the arrow assets, triangulated: x,z pairs in metres, centred, entered heading +Z, within 4 x 6 m.
    /// +X is the driver's right. Triangles wind clockwise seen from +Y and share whole edges.
    /// </summary>
    public static class ArrowShapes
    {
        /// <param name="kind"><c>straight</c>, <c>left</c>, <c>right</c> or <c>uturn</c>.</param>
        public static (float[] Xz, int[] Triangles) Get(string kind)
        {
            switch (kind)
            {
                case "straight": return Straight();
                case "right": return Right();
                case "left": return Mirror(Right());
                case "uturn": return UTurn();
                default: throw new ArgumentException("Unknown arrow kind: " + kind, nameof(kind));
            }
        }

        private static (float[], int[]) Straight() => (new[]
        {
            -0.7f, -3f,  -0.7f, 0.5f,  -2f, 0.5f,  0f, 3f,  2f, 0.5f,  0.7f, 0.5f,  0.7f, -3f,
        }, new[]
        {
            0, 1, 5,  0, 5, 6,             // shaft
            2, 3, 1,  1, 3, 5,  5, 3, 4,   // head
        });

        private static (float[], int[]) Right() => (new[]
        {
            -2f, -3f,  -2f, 2.1f,  0.4f, 2.1f,  0.4f, 3f,  2f, 1.5f,  0.4f, 0f,  0.4f, 0.9f,  -0.8f, 0.9f,  -0.8f, -3f,
        }, new[]
        {
            0, 1, 7,  0, 7, 8,             // shaft, mitred into the arm
            1, 2, 6,  1, 6, 7,             // arm
            2, 3, 4,  2, 4, 6,  6, 4, 5,   // head
        });

        /// <summary>Up on the right, round to the left, head pointing back (-Z).</summary>
        private static (float[], int[]) UTurn() => (new[]
        {
            -0.8f, -2f,  -2f, -0.4f,  -1.3f, -0.4f,  -1.3f, 2f,  -0.3f, 3f,  1f, 3f,  2f, 2f,  2f, -3f,
            1f, -3f,  1f, 1.6f,  0.6f, 2f,  0.1f, 2f,  -0.3f, 1.6f,  -0.3f, -0.4f,  0.4f, -0.4f,
        }, new[]
        {
            0, 1, 2,  0, 2, 13,  0, 13, 14,   // head
            2, 3, 12,  2, 12, 13,             // coming back
            3, 4, 11,  3, 11, 12,             // far left corner
            4, 5, 10,  4, 10, 11,             // top
            5, 6, 9,  5, 9, 10,               // far right corner
            6, 7, 8,  6, 8, 9,                // going out
        });

        private static (float[], int[]) Mirror((float[] Xz, int[] Triangles) shape)
        {
            for (int i = 0; i < shape.Xz.Length; i += 2)
                shape.Xz[i] = -shape.Xz[i];
            for (int i = 0; i < shape.Triangles.Length; i += 3) // mirroring reverses the winding
                (shape.Triangles[i + 1], shape.Triangles[i + 2]) = (shape.Triangles[i + 2], shape.Triangles[i + 1]);
            return shape;
        }
    }
}
