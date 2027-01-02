using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace MapMaker.Building
{
    /// <summary>
    /// The parts the "Signs &amp; Decor" assets are made of: runtime meshes, unlit materials and text labels. A part
    /// called <see cref="TintName"/> takes the item colour; an item without one (bare text) colours its
    /// <see cref="LabelName"/> instead.
    /// </summary>
    public static class AssetMeshes
    {
        public const string TintName = "Tint", LabelName = "Label", ColliderName = "AssetCollider";
        /// <summary>RoadCombined, the only layer cars collide with. Not one of their floor layers, so never "road".</summary>
        public const int SolidLayer = 16;

        // Unlit has no lighting: faces of a solid are told apart by these greys, picked by UV from a tiny texture.
        private static readonly float[] Shades = { 1f, 0.85f, 0.7f, 0.55f };
        private const int Top = 0, Front = 1, Side = 2, Bottom = 3;

        private static readonly Dictionary<Color32, Material> Materials = new Dictionary<Color32, Material>();
        private static Texture2D _shadeTexture;
        private static bool _noFont;

        public static Color Parse(string html) =>
            ColorUtility.TryParseHtmlString(html, out var c) ? c : throw new ArgumentException("Bad colour: " + html);

        /// <summary>The one material of <paramref name="color"/>, shared by every part of that colour.</summary>
        public static Material MaterialFor(Color color)
        {
            Color32 key = color;
            if (Materials.TryGetValue(key, out var m) && m) return m;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader) throw new InvalidOperationException("the URP Unlit shader was not found");
            if (!_shadeTexture)
            {
                _shadeTexture = new Texture2D(Shades.Length, 1) { name = "MapMakerShades", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int i = 0; i < Shades.Length; i++) _shadeTexture.SetPixel(i, 0, new Color(Shades[i], Shades[i], Shades[i]));
                _shadeTexture.Apply();
            }
            m = new Material(shader) { name = "MapMakerAsset " + ColorUtility.ToHtmlStringRGB(color) };
            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", _shadeTexture);
            return Materials[key] = m;
        }

        /// <summary>A child of <paramref name="parent"/> drawing <paramref name="mesh"/>; <paramref name="solid"/> adds a collider.</summary>
        public static GameObject Part(Transform parent, string name, Mesh mesh, Color color, bool solid = false)
        {
            var go = Child(parent, name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = MaterialFor(color);
            if (solid)
            {
                // A child of its own, so that the part stays off layer 16. MeshCollider.sharedMesh is stripped from the
                // game: Unity gives a new collider the mesh of the MeshFilter on its object.
                var body = Child(go.transform, ColliderName);
                body.layer = SolidLayer;
                body.AddComponent<MeshFilter>().sharedMesh = mesh;
                var c = body.AddComponent<MeshCollider>();
                c.convex = true; // also right for a mirrored (negative) scale
                if (c.bounds.size == Vector3.zero) Plugin.Log.LogError($"Signs & Decor: '{parent.name}' part '{name}' got no collision mesh");
            }
            return go;
        }

        /// <summary>
        /// A mesh that is measured but not drawn: a label's area, so the item's size does not depend on its text (which
        /// has no mesh while the prototype is inactive).
        /// </summary>
        public static void Area(Transform parent, Mesh mesh) => Child(parent, "Area").AddComponent<MeshFilter>().sharedMesh = mesh;

        private static GameObject Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>
        /// One line of text, sized to fit <paramref name="size"/> metres, facing -Z of its <paramref name="rotation"/>.
        /// <paramref name="parent"/> must be active, so that TextMeshPro wakes up. No font: logged, and no label.
        /// </summary>
        public static void Label(Transform parent, string text, Vector2 size, Vector3 position, Quaternion rotation, Color color)
        {
            var font = TMP_Settings.defaultFontAsset;
            if (!font)
            {
                if (!_noFont) Plugin.Log.LogError("Signs & Decor: no default TextMeshPro font, the assets have no text");
                _noFont = true;
                return;
            }
            var go = Child(parent, LabelName);
            var label = go.AddComponent<TextMeshPro>(); // turns the Transform into a RectTransform
            label.font = font;
            label.richText = false;
            label.parseCtrlCharacters = false; // a typed backslash-n stays on the one line
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 0.1f;
            label.fontSizeMax = 100f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = color;
            label.text = text;
            var t = label.rectTransform;
            t.sizeDelta = size;
            t.localPosition = position;
            t.localRotation = rotation;
            go.SetActive(!string.IsNullOrEmpty(text)); // an empty text mesh would still count in renderer bounds
        }

        /// <summary>Builds the text meshes of an active clone now, not at the next frame.</summary>
        public static void RefreshLabels(GameObject go)
        {
            foreach (var label in go.GetComponentsInChildren<TMP_Text>()) label.ForceMeshUpdate();
        }

        // ------------------------------------------------------------ meshes

        /// <summary>
        /// A flat outline (x, z pairs, clockwise seen from +Y, as <see cref="MapMaker.Format.Catalog.ArrowShapes"/>)
        /// with each point put at <paramref name="place"/>. <paramref name="doubleSided"/>: seen from behind too.
        /// </summary>
        public static Mesh Flat(float[] xz, int[] triangles, Func<float, float, Vector3> place, bool doubleSided = false)
        {
            var vertices = new Vector3[xz.Length / 2];
            var uvs = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = place(xz[2 * i], xz[2 * i + 1]);
                uvs[i] = ShadeUv(Top);
            }
            var tris = new List<int>(triangles);
            if (doubleSided)
                for (int i = 0; i < triangles.Length; i += 3)
                    tris.AddRange(new[] { triangles[i], triangles[i + 2], triangles[i + 1] });
            return Make(vertices, uvs, tris);
        }

        /// <summary>
        /// The outline of <see cref="Flat"/> with thickness, from <paramref name="low"/> to <paramref name="high"/>:
        /// top, bottom and sides, each point (x, height, z) put at <paramref name="place"/>, which may move and turn
        /// it but not mirror it. The sides are a darker shade, so the edge shows without lighting.
        /// </summary>
        public static Mesh Extrude(float[] xz, int[] triangles, float low, float high, Func<Vector3, Vector3> place)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            void Add(int shade, int i, float height)
            {
                tris.Add(vertices.Count);
                vertices.Add(place(new Vector3(xz[2 * i], height, xz[2 * i + 1])));
                uvs.Add(ShadeUv(shade));
            }
            var edges = new HashSet<(int, int)>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                for (int k = 0; k < 3; k++) Add(Top, triangles[t + k], high);
                for (int k = 2; k >= 0; k--) Add(Bottom, triangles[t + k], low);
                for (int k = 0; k < 3; k++) edges.Add((triangles[t + k], triangles[t + (k + 1) % 3]));
            }
            foreach (var (a, b) in edges)
            {
                if (edges.Contains((b, a))) continue; // shared by two triangles: inside the outline
                Add(Side, a, high); Add(Side, a, low); Add(Side, b, high);
                Add(Side, b, high); Add(Side, a, low); Add(Side, b, low);
            }
            return Make(vertices.ToArray(), uvs.ToArray(), tris);
        }

        /// <summary><see cref="Flat"/> for a <paramref name="width"/> x <paramref name="length"/> rectangle.</summary>
        public static Mesh Rectangle(float width, float length, Func<float, float, Vector3> place)
        {
            float x = width / 2, z = length / 2;
            return Flat(new[] { -x, -z, -x, z, x, z, x, -z }, new[] { 0, 1, 2, 0, 2, 3 }, place);
        }

        public static Mesh Box(Vector3 centre, Vector3 size, bool shaded)
        {
            var b = new Solid(centre, shaded);
            Vector3 P(int x, int y, int z) => centre + Vector3.Scale(size, new Vector3(x, y, z)) * 0.5f;
            b.Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), Top);
            b.Quad(P(-1, -1, -1), P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), Bottom);
            for (int s = -1; s <= 1; s += 2)
            {
                b.Quad(P(-1, -1, s), P(-1, 1, s), P(1, 1, s), P(1, -1, s), Front);
                b.Quad(P(s, -1, -1), P(s, 1, -1), P(s, 1, 1), P(s, -1, 1), Side);
            }
            return b.Mesh();
        }

        /// <summary>A cone standing on y = 0.</summary>
        public static Mesh Cone(float radius, float height, int sides)
        {
            var b = new Solid(new Vector3(0f, height / 3f, 0f), true);
            Vector3 Rim(int i) => new Vector3(Mathf.Cos(i * 2f * Mathf.PI / sides), 0f, Mathf.Sin(i * 2f * Mathf.PI / sides)) * radius;
            for (int i = 0; i < sides; i++)
            {
                b.Triangle(Rim(i), Rim(i + 1), new Vector3(0f, height, 0f), i % Bottom);
                b.Triangle(Rim(i), Rim(i + 1), Vector3.zero, Bottom);
            }
            return b.Mesh();
        }

        // Faces of a convex solid; each is wound to face away from the centre, whatever order its corners come in.
        private sealed class Solid
        {
            private readonly Vector3 _centre;
            private readonly bool _shaded;
            private readonly List<Vector3> _vertices = new List<Vector3>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<int> _triangles = new List<int>();

            public Solid(Vector3 centre, bool shaded) { _centre = centre; _shaded = shaded; }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int shade)
            {
                Triangle(a, b, c, shade);
                Triangle(a, c, d, shade);
            }

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, int shade)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), (a + b + c) / 3f - _centre) < 0f) (b, c) = (c, b);
                foreach (var v in new[] { a, b, c })
                {
                    _triangles.Add(_vertices.Count);
                    _vertices.Add(v);
                    _uvs.Add(ShadeUv(_shaded ? shade : Top));
                }
            }

            public Mesh Mesh() => Make(_vertices.ToArray(), _uvs.ToArray(), _triangles);
        }

        private static Vector2 ShadeUv(int shade) => new Vector2((shade + 0.5f) / Shades.Length, 0.5f);

        private static Mesh Make(Vector3[] vertices, Vector2[] uvs, List<int> triangles)
        {
            var mesh = new Mesh { name = "MapMakerAsset", vertices = vertices, uv = uvs, triangles = triangles.ToArray() };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
