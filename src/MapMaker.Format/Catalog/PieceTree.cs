using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MapMaker.Format.Catalog
{
    /// <summary>One node of the catalog palette tree. Leaves (and some inner nodes) carry piece ids.</summary>
    public sealed class PieceTreeNode
    {
        /// <summary>Separator of <see cref="Path"/> segments ('/' appears inside names such as "Tunnel/Pipe").</summary>
        public const string PathSeparator = " > ";

        public string Name { get; }
        /// <summary>Names from the root's child down to this node, joined by <see cref="PathSeparator"/>; "" for the root.</summary>
        public string Path { get; }
        public IReadOnlyList<PieceTreeNode> Children => _children;
        /// <summary>Pieces attached directly to this node (not to its children).</summary>
        public IReadOnlyList<string> PieceIds => _pieceIds;
        /// <summary>Number of pieces in this node and all its descendants.</summary>
        public int Count { get; internal set; }

        internal readonly List<PieceTreeNode> _children = new List<PieceTreeNode>();
        internal readonly List<string> _pieceIds = new List<string>();
        internal readonly Dictionary<string, PieceTreeNode> _byName = new Dictionary<string, PieceTreeNode>(StringComparer.Ordinal);
        internal string SortKey;

        public PieceTreeNode(string name, string path) { Name = name; Path = path; }

        internal int Finish(IComparer<PieceTreeNode> order)
        {
            _children.Sort(order);
            _pieceIds.Sort(StringComparer.Ordinal);
            Count = _pieceIds.Count;
            foreach (var c in _children) Count += c.Finish(order);
            return Count;
        }

        public static PieceTreeNode Empty() => new PieceTreeNode("All pieces", "");
    }

    /// <summary>One placement request for <see cref="PieceTreeBuilder"/>: the node names from the top level down, and optional sort keys.</summary>
    public struct PieceTreeEntry
    {
        public string PieceId;
        public string[] Path;
        /// <summary>Optional per-level sort keys (same length as <see cref="Path"/>); null entries sort by name.</summary>
        public string[] SortKeys;
    }

    /// <summary>Builds a deterministic tree: children sorted by sort key then name (ordinal), piece ids ordinal.</summary>
    public static class PieceTreeBuilder
    {
        public static PieceTreeNode Build(IEnumerable<PieceTreeEntry> entries)
        {
            var root = PieceTreeNode.Empty();
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.PieceId) || e.Path == null) continue;
                var node = root;
                for (int i = 0; i < e.Path.Length; i++)
                {
                    string name = string.IsNullOrEmpty(e.Path[i]) ? "?" : e.Path[i];
                    if (!node._byName.TryGetValue(name, out var child))
                    {
                        child = new PieceTreeNode(name, node.Path.Length == 0 ? name : node.Path + PieceTreeNode.PathSeparator + name);
                        child.SortKey = e.SortKeys != null && i < e.SortKeys.Length ? e.SortKeys[i] : null;
                        node._byName.Add(name, child);
                        node._children.Add(child);
                    }
                    node = child;
                }
                node._pieceIds.Add(e.PieceId);
            }
            root.Finish(Comparer<PieceTreeNode>.Create((a, b) =>
            {
                int c = string.CompareOrdinal(a.SortKey ?? a.Name, b.SortKey ?? b.Name);
                return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
            }));
            return root;
        }

        /// <summary>Indented text: one line per node with its piece count; leaves list nothing more.</summary>
        public static string Render(PieceTreeNode root, bool listIds = false)
        {
            var sb = new StringBuilder();
            sb.Append(root.Name).Append(" (").Append(root.Count).Append(")\n");
            foreach (var c in root.Children) Render(sb, c, 1, listIds);
            return sb.ToString();
        }

        private static void Render(StringBuilder sb, PieceTreeNode n, int depth, bool listIds)
        {
            sb.Append(' ', depth * 2).Append(n.Name).Append(" (").Append(n.Count).Append(")\n");
            if (listIds) foreach (var id in n.PieceIds) sb.Append(' ', depth * 2 + 2).Append("- ").Append(id).Append('\n');
            foreach (var c in n.Children) Render(sb, c, depth + 1, listIds);
        }

        /// <summary>Depth-first enumeration of every node (root included).</summary>
        public static IEnumerable<PieceTreeNode> Walk(PieceTreeNode root)
        {
            yield return root;
            foreach (var c in root.Children) foreach (var d in Walk(c)) yield return d;
        }
    }
}

namespace MapMaker.Format.Catalog
{
    /// <summary>What <see cref="PieceTreeLayout"/> needs to know about one catalog piece.</summary>
    public sealed class PieceTreeItem
    {
        public string Id;
        public string Family;
        /// <summary>Tiles: shape code (R017, Border016). Scenery: biome name.</summary>
        public string ShapeCode;
        /// <summary>Tiles: readable shape label (R10 flat). Scenery: top-level group under the biome prefab.</summary>
        public string ShapeLabel;
        public string Usage;
        public string ScaleKey;
        /// <summary>Tiles: mesh name; its part after the shape code (the border variant, e.g. B101) names the variant node.</summary>
        public string Mesh;
        /// <summary>Tiles: source track. Scenery: unused.</summary>
        public string Level;
        /// <summary>Stock instances behind this piece (weights the code label choice).</summary>
        public int Instances = 1;
        public bool IsScenery;
    }

    /// <summary>
    /// The catalog's tree layout: <c>All &gt; family</c> (Straight, Curve, ..., Traps, Signs &amp; Decor, Scenery), ids on the family node; Structure and
    /// Scenery have one more level of subcategories, and their ids are on that.
    /// Tiles placed vertical, upside-down or tilted are stage structures (bridge supports, walls, arches): they are
    /// filed under Structure unless their shape family is already Obstacle or Structure. Ids are unaffected.
    /// </summary>
    public static class PieceTreeLayout
    {
        public const string AllName = "All";

        public static PieceTreeNode Build(IEnumerable<PieceTreeItem> items) =>
            PieceTreeBuilder.Build(items.Where(i => i != null && !string.IsNullOrEmpty(i.Id)).Select(i =>
            {
                string fam = TreeFamily(i);
                string famKey = PieceFamilies.Rank(fam).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                var sub = Subcategory(i, fam);
                return sub == null
                    ? new PieceTreeEntry { PieceId = i.Id, Path = new[] { AllName, fam }, SortKeys = new[] { null, famKey } }
                    : new PieceTreeEntry { PieceId = i.Id, Path = new[] { AllName, fam, sub.Value.Name }, SortKeys = new[] { null, famKey, sub.Value.Key } };
            }));

        // Display order = array order. Anything else under Structure is a turned road piece (see Subcategory).
        private static readonly string[] StructureGroups = { "Walls & posts", "Pipes", "Road supports", "Rails & details", "Stretched" };

        private static readonly string[] SceneryGroups = { "Plants", "Animals", "Rocks & landforms", "Monuments", "Buildings", "Vehicles & track", "Other" };

        // Biome prefab group name prefixes, per SceneryGroups entry (the last, "Other", takes the rest).
        private static readonly string[][] SceneryPrefixes =
        {
            new[] { "Cactus", "Grass", "Trees", "Dandelion" },
            new[] { "Sheeps", "Cows", "Horses", "Pipinou" },
            new[] { "Mountain", "Iceberg", "SandStone", "SandArch", "Island" },
            new[] { "Pyramid", "Moais" },
            new[] { "CitySkyScraper", "CityCrane", "NuclearPlant" },
            new[] { "Train", "Track", "CarSkin_Accessory" },
        };

        private static (string Name, string Key)? Subcategory(PieceTreeItem i, string fam)
        {
            string[] groups;
            int n;
            if (fam == PieceFamilies.Scenery)
            {
                groups = SceneryGroups;
                n = Array.FindIndex(SceneryPrefixes, p => p.Any(x => (i.ShapeLabel ?? "").StartsWith(x, StringComparison.OrdinalIgnoreCase)));
                if (n < 0) n = groups.Length - 1;
            }
            else if (fam == PieceFamilies.Structure)
            {
                groups = StructureGroups;
                if (i.ShapeLabel == ShapeClassifier.StretchedLabel) n = 4;
                else if (i.Family == PieceFamilies.Structure) n = 0;
                else if (i.Family == PieceFamilies.Pipe) n = 1;
                else if (i.Family == PieceFamilies.Special || string.IsNullOrEmpty(i.Family)) n = 3;
                else n = 2;
            }
            else return null;
            return (groups[n], n.ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Family node a piece is filed under (see the class summary).</summary>
        public static string TreeFamily(PieceTreeItem i)
        {
            string fam = string.IsNullOrEmpty(i.Family) ? PieceFamilies.Special : i.Family;
            if (i.IsScenery || fam == PieceFamilies.Traps || fam == PieceFamilies.SignsDecor || fam == PieceFamilies.Obstacle || fam == PieceFamilies.Structure) return fam;
            bool structural = i.Usage == PieceUsage.Vertical || i.Usage == PieceUsage.UpsideDown || i.Usage == PieceUsage.Other;
            return structural ? PieceFamilies.Structure : fam;
        }
    }
}
