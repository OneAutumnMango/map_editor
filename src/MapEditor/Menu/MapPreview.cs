using System;
using System.Collections;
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

        /// <summary><see cref="Build"/>, cached per map file and its write time. Null: keep the host level's preview.</summary>
        public static Level.LevelPreviewMesh[] Get(MapEntry e)
        {
            // While the harvest runs the catalog is partial: build (and cache) nothing yet.
            if (e?.Doc?.Id == null || !PieceCatalog.Instance.IsReady) return null;
            var written = File.GetLastWriteTimeUtc(e.FilePath);
            // By file: an autosave shares its map's id.
            if (Cache.TryGetValue(e.FilePath, out var c))
            {
                if (c.Written == written) return c.Meshes;
                Destroy(c);
            }
            c = new Cached { Written = written, Meshes = Build(e.Doc) };
            Cache[e.FilePath] = c;
            return c.Meshes;
        }

        public static void Clear()
        {
            foreach (var c in Cache.Values) Destroy(c);
            Cache.Clear();
        }

        private static void Destroy(Cached c) => Destroy(c.Meshes);

        private static void Destroy(Level.LevelPreviewMesh[] meshes)
        {
            if (meshes == null) return;
            foreach (var m in meshes)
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

                    foreach (var renderer in template.Prototype.GetComponentsInChildren<Renderer>(true))
                    {
                        var source = Editor.CentrePivot.MeshOf(renderer);
                        if (source == null || !renderer.enabled || !Shown(renderer.transform, root)) continue;

                        vertices += source.vertexCount;
                        if (vertices > MaxVertices) return NoPreview(doc, $"more than {MaxVertices} vertices");

                        var matrix = Matrix4x4.identity;
                        for (var t = renderer.transform; t != root; t = t.parent)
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

        private const int IconSize = 256;
        private const int IconLayer = 31; // as the Edit Map preview; only the given camera draws the meshes
        private static readonly Color IconColour = new Color(0.10f, 0.12f, 0.16f, 1f);

        /// <summary>
        /// A 256x256 PNG of the map's preview, or of a plain colour when it has none or rendering fails. Takes one
        /// frame; <paramref name="done"/> always gets called.
        /// </summary>
        public static IEnumerator RenderIcon(MapDocument doc, Action<byte[]> done)
        {
            var meshes = PieceCatalog.Instance.IsReady ? Build(doc) : null;
            var target = new RenderTexture(IconSize, IconSize, 24);
            GameObject camera = null;
            byte[] png = null;
            try
            {
                bool drawn = false;
                try
                {
                    if (meshes != null)
                    {
                        camera = new GameObject("MapEditorIconCamera");
                        Draw(meshes, camera.AddComponent<Camera>(), target);
                        drawn = true;
                    }
                }
                catch (Exception e) { Plugin.Log.LogError($"[Preview] drawing the icon of '{doc.Id}' failed: {e}"); }
                if (drawn) yield return new WaitForEndOfFrame();
                try { png = ReadPng(drawn ? target : null); }
                catch (Exception e) { Plugin.Log.LogError($"[Preview] reading the icon of '{doc.Id}' failed: {e}"); }
            }
            finally
            {
                if (camera)
                {
                    camera.GetComponent<Camera>().targetTexture = null;
                    Object.Destroy(camera);
                }
                target.Release();
                Object.Destroy(target);
                Destroy(meshes);
            }
            done(png); // null only if even the plain icon failed: the export then says so
        }

        private static void Draw(Level.LevelPreviewMesh[] meshes, Camera camera, RenderTexture target)
        {
            camera.allowHDR = false;
            camera.targetTexture = target;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = IconColour;
            camera.fieldOfView = 30f;
            camera.cullingMask = 1 << IconLayer;

            // As the Edit Map screen frames it: the footprint 1 wide, the camera far enough to see all of it.
            var size = meshes[0].mesh.bounds.size;
            float diagonal = new Vector2(size.x, size.z).magnitude;
            float scale = 1f / (diagonal > 0f ? diagonal : size.y);
            float radius = 0.5f * new Vector2(diagonal, size.y).magnitude * scale;
            float distance = radius * 1.1f / Mathf.Sin(15f * Mathf.Deg2Rad);
            camera.transform.position = new Vector3(0f, 1.6f, -2.2f).normalized * distance;
            camera.transform.LookAt(Vector3.zero);
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = distance + 5f;

            var matrix = Matrix4x4.Scale(Vector3.one * scale);
            var materials = meshes[0].renderer.sharedMaterials;
            for (int s = 0; s < meshes[0].mesh.subMeshCount && s < materials.Length; s++)
                if (materials[s])
                    Graphics.RenderMesh(new RenderParams(materials[s]) { camera = camera, layer = IconLayer }, meshes[0].mesh, s, matrix);
        }

        // The render target's pixels, or the plain colour without one.
        private static byte[] ReadPng(RenderTexture source)
        {
            var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                if (source)
                {
                    RenderTexture.active = source;
                    texture.ReadPixels(new Rect(0, 0, IconSize, IconSize), 0, 0);
                }
                else
                {
                    var pixels = new Color[IconSize * IconSize];
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = IconColour;
                    texture.SetPixels(pixels);
                }
                texture.Apply();
                // The game strips EncodeToPNG; this is the overload it keeps.
                using (var png = ImageConversion.EncodeNativeArrayToPNG(texture.GetRawTextureData<byte>(), texture.graphicsFormat, IconSize, IconSize))
                    return png.ToArray();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.Destroy(texture);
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
