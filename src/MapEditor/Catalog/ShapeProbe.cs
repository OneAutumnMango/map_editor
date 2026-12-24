using System;
using System.Linq;
using MapEditor.Format.Catalog;
using UnityEngine;
using World;
using Object = UnityEngine.Object;

namespace MapEditor.Catalog
{
    /// <summary>
    /// Measures a tile's <see cref="ShapeProfile"/> for <see cref="ShapeClassifier"/>. Tile meshes are not
    /// readable, so a collider-only copy is put far away (y = -20000) in the canonical rotation Euler(270,0,0)
    /// and its own MeshCollider is raycast top-down on a grid of about 1 m cells (at most 20 per axis).
    /// Same method and rounding as the <c>[Debug] DumpScenes</c> profiles the rule set was tuned on.
    /// </summary>
    internal static class ShapeProbe
    {
        private static readonly Vector3 ProbeOrigin = new Vector3(0f, -20000f, 0f);
        private const int MaxCells = 20;

        public static ShapeProfile Measure(LevelTileObject tile, string mesh, Vector3 scale)
        {
            var p = new ShapeProfile { Mesh = mesh, ScaleX = R1(scale.x), ScaleY = R1(scale.y), ScaleZ = R1(scale.z) };
            var holder = new GameObject("MapEditorShapeProbe");
            holder.SetActive(false);
            try
            {
                var copy = Object.Instantiate(tile.gameObject, holder.transform, false);
                foreach (var tr in copy.GetComponentsInChildren<Transform>(true))
                    foreach (var c in tr.GetComponents<Component>().OrderBy(c => c is MonoBehaviour ? 0 : c is Renderer ? 1 : 2))
                        if (!(c is Transform) && !(c is MeshCollider)) Object.DestroyImmediate(c);
                copy.transform.position = ProbeOrigin;
                copy.transform.rotation = Quaternion.Euler(270f, 0f, 0f);
                copy.transform.localScale = scale;
                copy.SetActive(true);
                holder.SetActive(true);
                var road = copy.GetComponent<MeshCollider>();
                var all = copy.GetComponentsInChildren<MeshCollider>();
                if (road == null || all.Length == 0) { p.HasCollider = false; return p; }
                var b = all[0].bounds;
                foreach (var c in all) b.Encapsulate(c.bounds);
                p.SizeX = R1(b.size.x); p.SizeY = R1(b.size.y); p.SizeZ = R1(b.size.z);
                float cell = Mathf.Max(1f, Mathf.Max(b.size.x, b.size.z) / MaxCells);
                int nx = Mathf.Max(1, Mathf.RoundToInt(b.size.x / cell)), nz = Mathf.Max(1, Mathf.RoundToInt(b.size.z / cell));
                float cx = b.size.x / nx, cz = b.size.z / nz;
                p.Cell = (float)Math.Round(cx, 2);
                p.Height = new float?[nz, nx];
                p.Border = new bool[nz, nx];
                float top = b.max.y + 1f, len = b.size.y + 2f;
                for (int iz = 0; iz < nz; iz++)
                    for (int ix = 0; ix < nx; ix++)
                    {
                        int row = nz - 1 - iz; // row 0 = +Z, as in the dump
                        var ray = new Ray(new Vector3(b.min.x + (ix + 0.5f) * cx, top, b.min.z + (iz + 0.5f) * cz), Vector3.down);
                        if (road.Raycast(ray, out var hit, len)) p.Height[row, ix] = R1(hit.point.y - b.min.y);
                        else
                            foreach (var c in all)
                                if (c != road && c.Raycast(ray, out _, len)) { p.Border[row, ix] = true; break; }
                    }
                return p;
            }
            finally { Object.DestroyImmediate(holder); }
        }

        private static float R1(float v) => (float)Math.Round(v, 1, MidpointRounding.AwayFromZero);
    }
}
