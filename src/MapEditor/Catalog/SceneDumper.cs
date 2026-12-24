using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using Game.Levels;
using UnityEngine;
using World;
using UScene = UnityEngine.SceneManagement.Scene;

namespace MapEditor.Catalog
{
    /// <summary>
    /// Debug aid (<c>[Debug] DumpScenes</c>): writes each harvested level scene's full hierarchy, its
    /// LevelDefinition references, a height profile per distinct road tile mesh, and each biome prefab
    /// hierarchy to <c>BepInEx/config/MapEditor/scenes/</c>.
    /// </summary>
    internal static class SceneDumper
    {
        private static ConfigEntry<bool> _enabled;
        private static readonly HashSet<int> DumpedPrefabs = new HashSet<int>();
        // Internal in UnityEngine: first submesh of this renderer inside its static-batch combined mesh.
        private static readonly PropertyInfo StaticBatchIndex =
            typeof(Renderer).GetProperty("staticBatchIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static bool Enabled => _enabled != null && _enabled.Value;

        internal static void Init(ConfigFile config) =>
            _enabled = config.Bind("Debug", "DumpScenes", false,
                "During the harvest, write every level scene's hierarchy and every biome prefab to BepInEx/config/MapEditor/scenes/.");

        private static string Dir => System.IO.Path.Combine(Paths.ConfigPath, "MapEditor", "scenes");

        public static void DumpScene(string levelName, UScene scene, GameObject[] roots)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append($"# Level '{levelName}' scene '{scene.name}' ({roots.Length} roots)\n");
                sb.Append("# name [on|off] L<layer> pos rot {components} mesh=<name>(verts,R=readable) size=<own world bounds> sub=<subtree bounds> TILE|tiles=<n inside>\n\n");
                foreach (var r in roots) Write(sb, r.transform, 0);

                var def = roots.SelectMany(r => r.GetComponentsInChildren<LevelDefinition>(true)).FirstOrDefault();
                sb.Append("\n## LevelDefinition\n");
                if (def == null) sb.Append("none\n");
                else
                {
                    sb.Append($"environmentVisualRoot = {Path(def.environmentVisualRoot)}\n");
                    sb.Append($"environmentVisualsHolder = {Path(def.environmentVisualsHolder ? def.environmentVisualsHolder.transform : null)}\n");
                    sb.Append($"fogPlane = {Path(def.fogPlane ? def.fogPlane.transform : null)}\n");
                    sb.Append($"tiles = {def.tiles?.Count}, checkpoints = {def.checkpoints?.Count}, scorePointZones = {def.scorePointZones?.Count}, speedCameras = {def.speedCameras?.Count}\n");
                    foreach (var b in def.environmentBiomes ?? new List<LevelEnvironmentBiome>())
                        sb.Append($"biome {(b ? b.name : "null")} surface={(b && b.matchingSurface ? b.matchingSurface.name : "-")} prefab={(b && b.prefabToInstantiate ? b.prefabToInstantiate.name : "-")}\n");
                    var rush = def.rushModeEnvironmentBiome;
                    sb.Append($"rushModeBiome {(rush ? rush.name : "null")} prefab={(rush && rush.prefabToInstantiate ? rush.prefabToInstantiate.name : "-")}\n");
                    foreach (var o in def.inSceneObstacles ?? new List<Obstacles.Obstacle>())
                        sb.Append($"inSceneObstacle {Path(o ? o.transform : null)} description={(o && o.description ? o.description.name : "-")} prefab={(o && o.description && o.description.prefab ? o.description.prefab.name : "-")}\n");
                    foreach (var b in (def.environmentBiomes ?? new List<LevelEnvironmentBiome>()).Append(rush))
                        if (b && b.prefabToInstantiate && DumpedPrefabs.Add(b.prefabToInstantiate.GetInstanceID()))
                            DumpPrefab(b.prefabToInstantiate);
                }

                // Tile meshes are not readable, but their MeshColliders can be raycast: profile a collider-only copy of
                // one instance per distinct mesh + scale, in the canonical upright orientation Euler(270, 0, 0).
                sb.Append("\n## Road tile profiles (one per distinct mesh + scale, root tiles only, raycast on a collider-only copy at rot (270,0,0))\n");
                sb.Append("# grid over X (columns, -X first) and Z (rows, +Z first); value = height of the tile's own (road) collider above the bounds bottom;\n");
                sb.Append("# '#' = only a nested Border collider here, '.' = nothing; size/pivot are in the canonical frame\n");
                var groups = roots.SelectMany(r => r.GetComponentsInChildren<LevelTileObject>(true))
                    .Where(t => t.nonBatchedMesh != null && (t.transform.parent == null || t.transform.parent.GetComponentInParent<LevelTileObject>(true) == null))
                    .GroupBy(t => t.nonBatchedMesh.name + " " + V(t.transform.lossyScale));
                foreach (var g in groups.OrderBy(g => g.Key, StringComparer.Ordinal))
                    Profile(sb, g.First(), g.Count(), string.Join(" ", g.Select(t => V(t.transform.eulerAngles)).Distinct().Take(6)));
                Save(levelName, sb);
            }
            catch (Exception e) { Plugin.Log.LogError($"Scene dump of '{levelName}' failed: {e}"); }
        }

        private static void DumpPrefab(GameObject prefab)
        {
            var sb = new StringBuilder($"# Biome prefab '{prefab.name}'\n\n");
            Write(sb, prefab.transform, 0);
            Save("biome_" + prefab.name, sb);
        }

        private static void Save(string name, StringBuilder sb)
        {
            Directory.CreateDirectory(Dir);
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            File.WriteAllText(System.IO.Path.Combine(Dir, name + ".txt"), sb.ToString());
        }

        private static Bounds? Write(StringBuilder sb, Transform t, int depth)
        {
            var go = t.gameObject;
            var own = OwnBounds(t, out string mesh);
            Bounds? sub = own;
            var childText = new StringBuilder();
            foreach (Transform c in t)
            {
                var cb = Write(childText, c, depth + 1);
                if (cb.HasValue) { if (sub.HasValue) { var s = sub.Value; s.Encapsulate(cb.Value); sub = s; } else sub = cb; }
            }
            sb.Append(' ', depth * 2).Append(go.name).Append(go.activeSelf ? " [on]" : " [off]").Append(" L").Append(go.layer);
            sb.Append($" pos={V(t.position)} rot={V(t.eulerAngles)}");
            sb.Append(" {").Append(string.Join(",", go.GetComponents<Component>().Where(c => !(c is Transform)).Select(c => c == null ? "Missing" : c.GetType().Name))).Append('}');
            if (mesh != null) sb.Append(" mesh=").Append(mesh);
            if (own.HasValue) sb.Append(" size=").Append(V(own.Value.size));
            if (t.childCount > 0 && sub.HasValue) sb.Append(" sub=").Append(V(sub.Value.size));
            if (go.GetComponent<LevelTileObject>() != null) sb.Append(" TILE");
            else { int n = go.GetComponentsInChildren<LevelTileObject>(true).Length; if (n > 0) sb.Append(" tiles=").Append(n); }
            sb.Append('\n').Append(childText);
            return sub;
        }

        // World AABB of this object's own mesh. Renderer.bounds is empty while inactive, so use mesh data:
        // the tile's nonBatchedMesh, the static-batch submesh range (already world space), or the plain mesh.
        private static Bounds? OwnBounds(Transform t, out string meshName)
        {
            meshName = null;
            var tile = t.GetComponent<LevelTileObject>();
            var mf = t.GetComponent<MeshFilter>();
            var mr = t.GetComponent<MeshRenderer>();
            Mesh m = tile != null && tile.nonBatchedMesh != null ? tile.nonBatchedMesh : mf != null ? mf.sharedMesh : null;
            if (m == null) return null;
            bool batched = m.name.StartsWith("Combined Mesh", StringComparison.Ordinal);
            meshName = $"{m.name}({m.vertexCount},R={(m.isReadable ? 1 : 0)}{(batched ? ",batched" : "")})";
            if (!batched) return Transform(m.bounds, t.localToWorldMatrix);
            if (mr == null || StaticBatchIndex == null) return null;
            int first = (int)StaticBatchIndex.GetValue(mr, null);
            Bounds? b = null;
            for (int i = 0; i < mr.sharedMaterials.Length && first + i < m.subMeshCount; i++)
            {
                var sm = m.GetSubMesh(first + i).bounds;
                if (b.HasValue) { var x = b.Value; x.Encapsulate(sm); b = x; } else b = sm;
            }
            return b;
        }

        private static Bounds Transform(Bounds mb, Matrix4x4 m)
        {
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var w = m.MultiplyPoint3x4(c);
                min = Vector3.Min(min, w); max = Vector3.Max(max, w);
            }
            var b = new Bounds(); b.SetMinMax(min, max); return b;
        }

        private static readonly Vector3 ProbeOrigin = new Vector3(0f, -20000f, 0f);

        private static void Profile(StringBuilder sb, LevelTileObject tile, int count, string rotations)
        {
            var src = tile.transform;
            sb.Append($"\n### {tile.name} x{count} mesh={tile.nonBatchedMesh.name} scale={V(src.lossyScale)} rots={rotations}");
            var holder = new GameObject("MapEditorProfileProbe");
            holder.SetActive(false);
            try
            {
                var copy = UnityEngine.Object.Instantiate(tile.gameObject, holder.transform, false);
                foreach (var tr in copy.GetComponentsInChildren<Transform>(true))
                    foreach (var c in tr.GetComponents<Component>().OrderBy(c => c is MonoBehaviour ? 0 : c is Renderer ? 1 : 2))
                        if (!(c is Transform) && !(c is MeshCollider)) UnityEngine.Object.DestroyImmediate(c);
                copy.transform.position = ProbeOrigin;
                copy.transform.rotation = Quaternion.Euler(270f, 0f, 0f);
                copy.transform.localScale = src.lossyScale;
                copy.SetActive(true);
                holder.SetActive(true);
                var road = copy.GetComponent<MeshCollider>();
                var all = copy.GetComponentsInChildren<MeshCollider>();
                if (road == null || all.Length == 0) { sb.Append(" no collider\n"); return; }
                var b = all[0].bounds;
                foreach (var c in all) b.Encapsulate(c.bounds);
                sb.Append($" size={V(b.size)} pivot={V(ProbeOrigin - b.min)} colliders={all.Length}\n");
                // Cells divide the bounds exactly (about 1 m, at most 20 per axis), so edge cells sit on the edges.
                float cell = Mathf.Max(1f, Mathf.Max(b.size.x, b.size.z) / 20f);
                int nx = Mathf.Max(1, Mathf.RoundToInt(b.size.x / cell)), nz = Mathf.Max(1, Mathf.RoundToInt(b.size.z / cell));
                float cx = b.size.x / nx, cz = b.size.z / nz;
                sb.Append($"grid {nx}x{nz} cell={cx:F2}x{cz:F2}m\n");
                float top = b.max.y + 1f, len = b.size.y + 2f;
                var layers = new StringBuilder("layers (up-facing road surfaces stacked in this cell, from repeated downward rays)\n");
                bool layered = false;
                for (int iz = nz - 1; iz >= 0; iz--)
                {
                    for (int ix = 0; ix < nx; ix++)
                    {
                        float px = b.min.x + (ix + 0.5f) * cx, pz = b.min.z + (iz + 0.5f) * cz;
                        var ray = new Ray(new Vector3(px, top, pz), Vector3.down);
                        if (road.Raycast(ray, out var hit, len)) sb.Append($"{hit.point.y - b.min.y,5:F1}");
                        else sb.Append(all.Any(c => c != road && c.Raycast(ray, out _, len)) ? "    #" : "    .");
                        int n = 0;
                        for (float y = top; n < 9 && road.Raycast(new Ray(new Vector3(px, y, pz), Vector3.down), out var h2, y - b.min.y + 1f); y = h2.point.y - 0.05f) n++;
                        if (n > 1) layered = true;
                        layers.Append(n);
                    }
                    sb.Append('\n');
                    layers.Append('\n');
                }
                if (layered) sb.Append(layers);
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); }
        }

        private static string Path(Transform t)
        {
            if (t == null) return "null";
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string V(Vector3 v) => $"({v.x:F1},{v.y:F1},{v.z:F1})";
    }
}
