using System;
using System.Collections.Generic;
using System.IO;
using Game.Levels;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using UnityEngine;
using UnityEngine.Rendering;
using World;
using Object = UnityEngine.Object;

namespace MapEditor.Menu
{
    /// <summary>
    /// The spinning track preview of a custom map in the level select: the map's pieces merged into one mesh (one
    /// submesh per material), centred, for <c>LevelSelect.Update</c> to draw like a stock level's.
    /// </summary>
    public static class MapPreview
    {
        private const int MaxVertices = 200000;

        private class Cached
        {
            public DateTime Written;
            public Level.LevelPreviewMesh[] Meshes; // null: no preview
        }

        private static readonly Dictionary<string, Cached> Cache = new Dictionary<string, Cached>(StringComparer.Ordinal);

        /// <summary><see cref="Build"/>, cached per map id and file write time. Null: keep the host level's preview.</summary>
        public static Level.LevelPreviewMesh[] Get(MapEntry e)
        {
            // While the harvest runs the catalog is partial: build (and cache) nothing yet.
            if (e?.Doc?.Id == null || !PieceCatalog.Instance.IsReady) return null;
            var written = File.GetLastWriteTimeUtc(e.FilePath);
            if (Cache.TryGetValue(e.Doc.Id, out var c))
            {
                if (c.Written == written) return c.Meshes;
                Destroy(c);
            }
            c = new Cached { Written = written, Meshes = Build(e.Doc) };
            Cache[e.Doc.Id] = c;
            return c.Meshes;
        }

        public static void Clear()
        {
            foreach (var c in Cache.Values) Destroy(c);
            Cache.Clear();
        }

        private static void Destroy(Cached c)
        {
            if (c.Meshes == null) return;
            foreach (var m in c.Meshes)
            {
                if (m.mesh) Object.Destroy(m.mesh);
                if (m.renderer) Object.Destroy(m.renderer.gameObject);
            }
        }

        /// <summary>
        /// Null when the map has no pieces, every piece is missing, it has more than 200,000 vertices, its bounds
        /// are empty, or merging fails.
        /// </summary>
        public static Level.LevelPreviewMesh[] Build(MapDocument doc)
        {
            if (doc?.Pieces == null || doc.Pieces.Count == 0) return null;

            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var readable = new Dictionary<Mesh, Mesh>();
            var temporary = new List<Mesh>();
            Mesh result = null;
            try
            {
                int meshes = 0, vertices = 0, missing = 0;
                foreach (var piece in doc.Pieces)
                {
                    if (!PieceCatalog.Instance.TryGet(piece.Piece, out var template) || template?.Prototype == null)
                    {
                        missing++;
                        continue;
                    }
                    var info = template.Info;
                    // Same pose as MapBuilder: it replaces the prototype root's local transform.
                    var pose = Matrix4x4.TRS(HostLevelAdapter.ToVec(piece.Pos),
                        HostLevelAdapter.ToQuat(piece.Rot) * info.NativeRotation,
                        Vector3.Scale(HostLevelAdapter.ToVec(piece.Scale), info.NativeScale));
                    var root = template.Prototype.transform;

                    foreach (var filter in template.Prototype.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var source = filter.sharedMesh;
                        var renderer = filter.GetComponent<MeshRenderer>();
                        if (source == null || renderer == null || !renderer.enabled || !Shown(filter.transform, root)) continue;

                        vertices += source.vertexCount;
                        if (vertices > MaxVertices) return NoPreview(doc, $"more than {MaxVertices} vertices");

                        var matrix = Matrix4x4.identity;
                        for (var t = filter.transform; t != root; t = t.parent)
                            matrix = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * matrix;
                        matrix = pose * matrix;

                        if (!readable.TryGetValue(source, out var mesh))
                        {
                            mesh = source.isReadable ? source : ReadBack(source, temporary);
                            readable[source] = mesh;
                        }

                        var materials = renderer.sharedMaterials;
                        for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
                        {
                            if (materials[s] == null) continue;
                            if (!byMaterial.TryGetValue(materials[s], out var list))
                                byMaterial[materials[s]] = list = new List<CombineInstance>();
                            list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = matrix });
                        }
                        meshes++;
                    }
                }
                if (byMaterial.Count == 0) return NoPreview(doc, $"nothing to show, {missing} missing pieces");

                // One mesh per material first, then those as the submeshes of the result.
                var order = new List<Material>();
                var parts = new List<CombineInstance>();
                foreach (var pair in byMaterial)
                {
                    var part = new Mesh { indexFormat = IndexFormat.UInt32 };
                    temporary.Add(part);
                    part.CombineMeshes(pair.Value.ToArray(), true, true);
                    parts.Add(new CombineInstance { mesh = part });
                    order.Add(pair.Key);
                }
                result = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
                result.CombineMeshes(parts.ToArray(), false, false);

                if (result.vertexCount > MaxVertices) return NoPreview(doc, $"more than {MaxVertices} vertices");
                result.RecalculateBounds();
                var centre = result.bounds.center;
                var points = result.vertices;
                for (int i = 0; i < points.Length; i++) points[i] -= centre;
                result.vertices = points;
                result.RecalculateBounds();
                if (result.bounds.size == Vector3.zero) return NoPreview(doc, "empty bounds");

                var holder = new GameObject("MapEditorPreview_" + doc.Id);
                holder.hideFlags = HideFlags.HideAndDontSave;
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
                var target = holder.AddComponent<MeshRenderer>();
                target.sharedMaterials = order.ToArray();

                Plugin.Log.LogInfo($"[Preview] '{doc.Id}': {meshes} meshes, {result.vertexCount} vertices, {missing} missing pieces");
                var preview = new[] { new Level.LevelPreviewMesh(result, target, new Surface[0]) };
                result = null; // now owned by the preview
                return preview;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Preview] '{doc.Id}' failed: {e}");
                return null;
            }
            finally
            {
                if (result) Object.Destroy(result);
                foreach (var m in temporary)
                    if (m) Object.Destroy(m);
            }
        }

        private static Level.LevelPreviewMesh[] NoPreview(MapDocument doc, string why)
        {
            Plugin.Log.LogInfo($"[Preview] '{doc.Id}': none ({why})");
            return null;
        }

        // The prototype root itself is inactive, so activeInHierarchy says nothing.
        private static bool Shown(Transform t, Transform root)
        {
            for (; t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        // The game's tile meshes are not readable and CombineMeshes refuses those: copy them back from the GPU.
        private static Mesh ReadBack(Mesh source, List<Mesh> temporary)
        {
            var copy = new Mesh();
            temporary.Add(copy);
            copy.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
            for (int stream = 0; stream < source.vertexBufferCount; stream++)
                using (var buffer = source.GetVertexBuffer(stream))
                {
                    var data = new byte[buffer.count * buffer.stride];
                    buffer.GetData(data);
                    copy.SetVertexBufferData(data, 0, 0, data.Length, stream);
                }
            using (var buffer = source.GetIndexBuffer())
            {
                copy.SetIndexBufferParams(buffer.count, source.indexFormat);
                if (source.indexFormat == IndexFormat.UInt16)
                {
                    var data = new ushort[buffer.count];
                    buffer.GetData(data);
                    copy.SetIndexBufferData(data, 0, 0, data.Length);
                }
                else
                {
                    var data = new uint[buffer.count];
                    buffer.GetData(data);
                    copy.SetIndexBufferData(data, 0, 0, data.Length);
                }
            }
            copy.subMeshCount = source.subMeshCount;
            for (int s = 0; s < source.subMeshCount; s++) copy.SetSubMesh(s, source.GetSubMesh(s));
            return copy;
        }
    }
}
