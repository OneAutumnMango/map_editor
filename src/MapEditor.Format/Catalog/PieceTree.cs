using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MapEditor.Format.Catalog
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

namespace MapEditor.Format.Catalog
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
    /// The catalog's tree layout:
    /// tiles <c>Family &gt; "code · label" &gt; "usage · border · scale[ · label]" &gt; source track[ ~n]</c>;
    /// scenery <c>Scenery &gt; biome &gt; group</c> (ids on the group node);
    /// obstacles <c>Traps &gt; type</c> (their <see cref="PieceTreeItem.ShapeLabel"/>; ids on the type node).
    /// Tiles placed vertical, upside-down or tilted are stage structures (bridge supports, walls, arches): they are
    /// filed under Structure unless their shape family is already Obstacle or Structure. Ids are unaffected.
    /// </summary>
    public static class PieceTreeLayout
    {
        public const string Dot = " · ";

        private static readonly string[] UsageOrder = { PieceUsage.Road, PieceUsage.UpsideDown, PieceUsage.Vertical, PieceUsage.Other };

        public static PieceTreeNode Build(IEnumerable<PieceTreeItem> items)
        {
            var list = items.Where(i => i != null && !string.IsNullOrEmpty(i.Id)).ToList();
            // Code label per (tree family, code): the label with the most instances; ties -> ordinal smallest.
            var codeLabel = list.Where(i => !i.IsScenery && i.Family != PieceFamilies.Traps)
                .GroupBy(i => (TreeFamily(i), i.ShapeCode))
                .ToDictionary(g => g.Key, g => g.GroupBy(i => i.ShapeLabel ?? "")
                    .Select(lg => (label: lg.Key, n: lg.Sum(i => i.Instances)))
                    .OrderByDescending(t => t.n).ThenBy(t => t.label, StringComparer.Ordinal).First().label);

            var entries = new List<PieceTreeEntry>();
            foreach (var i in list)
            {
                string fam = TreeFamily(i);
                string famKey = PieceFamilies.Rank(fam).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                if (fam == PieceFamilies.Traps)
                {
                    entries.Add(new PieceTreeEntry { PieceId = i.Id, Path = new[] { fam, i.ShapeLabel ?? "?" }, SortKeys = new[] { famKey, null } });
                    continue;
                }
                if (i.IsScenery)
                {
                    entries.Add(new PieceTreeEntry
                    {
                        PieceId = i.Id,
                        Path = new[] { fam, i.ShapeCode ?? "?", i.ShapeLabel ?? "?" },
                        SortKeys = new[] { famKey, null, null },
                    });
                    continue;
                }
                string label = codeLabel[(fam, i.ShapeCode)];
                string codeNode = string.IsNullOrEmpty(label) ? i.ShapeCode : i.ShapeCode + Dot + label;
                string border = !string.IsNullOrEmpty(i.Mesh) && i.Mesh.StartsWith(i.ShapeCode ?? "", StringComparison.Ordinal)
                    ? i.Mesh.Substring((i.ShapeCode ?? "").Length) : "";
                string variant = (i.Usage ?? PieceUsage.Road) + (border.Length > 0 ? Dot + border : "") + Dot + i.ScaleKey;
                if (!string.IsNullOrEmpty(i.ShapeLabel) && i.ShapeLabel != label) variant += Dot + i.ShapeLabel;
                int u = Array.IndexOf(UsageOrder, i.Usage);
                string variantKey = (u < 0 ? UsageOrder.Length : u) + "|" + variant;
                entries.Add(new PieceTreeEntry
                {
                    PieceId = i.Id,
                    Path = new[] { fam, codeNode, variant, (i.Level ?? "?") + LayoutSuffix(i.Id) },
                    SortKeys = new[] { famKey, i.ShapeCode, variantKey, null },
                });
            }
            return PieceTreeBuilder.Build(entries);
        }

        /// <summary>Family node a piece is filed under (see the class summary).</summary>
        public static string TreeFamily(PieceTreeItem i)
        {
            string fam = string.IsNullOrEmpty(i.Family) ? PieceFamilies.Special : i.Family;
            if (i.IsScenery || fam == PieceFamilies.Traps || fam == PieceFamilies.Obstacle || fam == PieceFamilies.Structure) return fam;
            bool structural = i.Usage == PieceUsage.Vertical || i.Usage == PieceUsage.UpsideDown || i.Usage == PieceUsage.Other;
            return structural ? PieceFamilies.Structure : fam;
        }

        // "tile/.../Aqueduc~2" (a second nested-tile layout of the same mesh) -> " ~2".
        private static string LayoutSuffix(string id)
        {
            int slash = id.LastIndexOf('/'), tilde = id.LastIndexOf('~');
            return tilde > slash ? " " + id.Substring(tilde) : "";
        }
    }
}
