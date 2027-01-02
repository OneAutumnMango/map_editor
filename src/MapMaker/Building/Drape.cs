using System;
using System.Collections.Generic;
using MapMaker.Editor;
using MapMaker.Format.Catalog;
using TMPro;
using UnityEngine;
using World;
using UObject = UnityEngine.Object;

namespace MapMaker.Building
{
    /// <summary>
    /// Lays the flat "Signs &amp; Decor" items onto the road under them: each vertex of a finely cut copy of the mesh is
    /// dropped along the item's down axis onto the tile colliders. Only the drawn mesh changes.
    /// </summary>
    public static class Drape
    {
        private const float Reach = 2f, Lift = 0.03f, MaxEdge = 0.5f;
        // A scaled-up item is cut coarser than MaxEdge, to about 4 x this many triangles (scale goes up to 100).
        private const float MaxCells = 500f;
        private static readonly RaycastHit[] Hits = new RaycastHit[16];
        private static bool _logged;

        /// <summary>On a renderer that draws a draped mesh; remembers what it was made from.</summary>
        internal sealed class Draped : MonoBehaviour
        {
            public Mesh Source, Mesh;
            private void OnDestroy() { if (Mesh) Destroy(Mesh); }
        }

        /// <summary>True for a piece object (named <c>"{index}:{pieceId}"</c>) whose item lies on the road.</summary>
        public static bool Drapes(GameObject go) =>
            go && AssetIds.TryGet(go.name.Substring(go.name.IndexOf(':') + 1), out var asset) && asset.Drapes;

        /// <summary>
        /// Drapes an active piece where it now is, always from the undraped mesh, so it is safe to repeat. Nothing
        /// for pieces that do not drape. A failure is logged once and leaves the item flat.
        /// </summary>
        public static void Apply(GameObject go)
        {
            if (!Drapes(go)) return;
            try
            {
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                    if (r.gameObject.name != SelectionHighlight.OverlayName) Part(go.transform.up, r);
            }
            catch (Exception e)
            {
                if (!_logged) { _logged = true; Plugin.Log.LogError($"Signs & Decor: draping '{go.name}' failed (logged once): {e}"); }
            }
        }

        /// <summary>
        /// Makes rays see the colliders of a piece that was just moved. Physics.SyncTransforms is stripped from the
        /// game; a collider that is enabled again is set up where its object is.
        /// </summary>
        public static void Sync(GameObject go)
        {
            if (!go) return;
            foreach (var c in go.GetComponentsInChildren<Collider>())
                if (c.enabled && c.gameObject.layer == 0) { c.enabled = false; c.enabled = true; }
        }

        private static void Part(Vector3 up, MeshRenderer renderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (!filter) return;
            var draped = renderer.GetComponent<Draped>();
            // Text owns its mesh and rebuilds it in place; other parts share the prototype's, which is never written.
            var text = renderer.GetComponent<TMP_Text>();
            var fallbackFont = renderer.GetComponent<TMP_SubMesh>();
            var source = text ? text.mesh : fallbackFont ? fallbackFont.mesh : draped ? draped.Source : filter.sharedMesh;
            if (!source) return;

            // Only the corners that are drawn: a text mesh keeps unused ones, all at its centre.
            var all = source.vertices;
            var corners = source.triangles;
            var kept = new List<int>(); // source index of each kept vertex
            var remap = new Dictionary<int, int>();
            var triangles = new List<int>(corners.Length);
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                if (all[corners[i]] == all[corners[i + 1]] && all[corners[i]] == all[corners[i + 2]]) continue;
                for (int k = i; k < i + 3; k++)
                {
                    if (!remap.TryGetValue(corners[k], out int v))
                    {
                        remap[corners[k]] = v = kept.Count;
                        kept.Add(corners[k]);
                    }
                    triangles.Add(v);
                }
            }
            if (kept.Count == 0) return;

            // Cut in the mesh's own plane (the two widest axes), measured in world metres.
            var toWorld = renderer.transform.localToWorldMatrix;
            var scale = new Vector3(toWorld.MultiplyVector(Vector3.right).magnitude,
                                    toWorld.MultiplyVector(Vector3.up).magnitude,
                                    toWorld.MultiplyVector(Vector3.forward).magnitude);
            var size = Vector3.Scale(source.bounds.size, scale);
            int flat = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;
            int a = flat == 0 ? 1 : 0, b = flat == 2 ? 1 : 2;
            var plane = new float[kept.Count * 2];
            for (int i = 0; i < kept.Count; i++)
            {
                plane[2 * i] = all[kept[i]][a] * scale[a];
                plane[2 * i + 1] = all[kept[i]][b] * scale[b];
            }
            float area = 0f;
            for (int i = 0; i < triangles.Count; i += 3)
            {
                int p = 2 * triangles[i], q = 2 * triangles[i + 1], r = 2 * triangles[i + 2];
                area += Mathf.Abs((plane[q] - plane[p]) * (plane[r + 1] - plane[p + 1]) -
                                  (plane[r] - plane[p]) * (plane[q + 1] - plane[p + 1])) / 2f;
            }
            var cut = MeshSubdivision.Split(plane, triangles.ToArray(), Mathf.Max(MaxEdge, Mathf.Sqrt(area / MaxCells)));

            int count = cut.T.Length;
            var vertices = new Vector3[count];
            var uv = source.uv;
            var uv2 = source.uv2;
            var colors = source.colors32;
            var normals = source.normals; // the text shader reads these
            var tangents = source.tangents;
            var newUv = uv.Length == all.Length ? new Vector2[count] : null;
            var newUv2 = uv2.Length == all.Length ? new Vector2[count] : null;
            var newColors = colors.Length == all.Length ? new Color32[count] : null;
            var newNormals = normals.Length == all.Length ? new Vector3[count] : null;
            var newTangents = tangents.Length == all.Length ? new Vector4[count] : null;
            for (int i = 0; i < count; i++)
            {
                int from = i < kept.Count ? kept[i] : -1, p = cut.FromA[i], q = cut.FromB[i];
                float t = cut.T[i];
                vertices[i] = from >= 0 ? all[from] : Vector3.Lerp(vertices[p], vertices[q], t);
                if (newUv != null) newUv[i] = from >= 0 ? uv[from] : Vector2.Lerp(newUv[p], newUv[q], t);
                if (newUv2 != null) newUv2[i] = from >= 0 ? uv2[from] : Vector2.Lerp(newUv2[p], newUv2[q], t);
                if (newColors != null) newColors[i] = from >= 0 ? colors[from] : Color32.Lerp(newColors[p], newColors[q], t);
                if (newNormals != null) newNormals[i] = from >= 0 ? normals[from] : newNormals[p];
                if (newTangents != null) newTangents[i] = from >= 0 ? tangents[from] : newTangents[p];
            }

            // After the cut, which interpolates between the flat positions.
            var toLocal = renderer.transform.worldToLocalMatrix;
            for (int i = 0; i < count; i++)
                if (Land(toWorld.MultiplyPoint3x4(vertices[i]), up, out var on))
                    vertices[i] = toLocal.MultiplyPoint3x4(on);

            if (!draped) draped = renderer.gameObject.AddComponent<Draped>();
            if (!text && !fallbackFont) draped.Source = source;
            var mesh = draped.Mesh;
            if (!mesh) draped.Mesh = mesh = new Mesh { name = "MapMakerDraped" };
            else mesh.Clear(); // the same mesh object: the selection highlight draws it too
            mesh.vertices = vertices;
            if (newUv != null) mesh.uv = newUv;
            if (newUv2 != null) mesh.uv2 = newUv2;
            if (newColors != null) mesh.colors32 = newColors;
            if (newNormals != null) mesh.normals = newNormals;
            if (newTangents != null) mesh.tangents = newTangents;
            mesh.triangles = cut.Triangles;
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
        }

        // The nearest road tile at most Reach above or below, and Lift off it.
        private static bool Land(Vector3 point, Vector3 up, out Vector3 on)
        {
            int n = Physics.RaycastNonAlloc(point + up * Reach, -up, Hits, 2f * Reach, 1 << 0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            on = default;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance >= nearest || !h.collider || !h.collider.GetComponentInParent<LevelTileObject>()) continue;
                nearest = h.distance;
                on = h.point + h.normal * Lift;
            }
            return nearest < float.MaxValue;
        }
    }
}
