using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Catalog;
using UnityEngine;

namespace MapEditor.Catalog
{
    /// <summary>In-memory catalog of harvested pieces. Prototypes live under an inactive DontDestroyOnLoad root.</summary>
    public class PieceCatalog : IPieceCatalog
    {
        private static PieceCatalog _instance;
        public static PieceCatalog Instance => _instance ?? (_instance = new PieceCatalog());

        /// <summary>What an old id needs besides its canonical piece: the old instance's native transform.</summary>
        public struct AliasPose
        {
            public Quaternion Rotation;
            public Vector3 Scale;
            /// <summary>Surface of the old instance when it differs from the canonical piece's; else null.</summary>
            public string Surface;
        }

        private readonly Dictionary<string, PieceTemplate> _byId = new Dictionary<string, PieceTemplate>();
        private readonly List<PieceInfo> _all = new List<PieceInfo>();
        private readonly PieceAliasTable<AliasPose> _aliases = new PieceAliasTable<AliasPose>();
        private readonly Dictionary<string, PieceTemplate> _aliasTemplates = new Dictionary<string, PieceTemplate>();

        /// <summary>Inactive parent of every prototype (and of temporary harvest clones).</summary>
        public Transform Root { get; }

        public bool IsReady { get; private set; }
        public IReadOnlyList<PieceInfo> All => _all;
        public int Count => _all.Count;
        public PieceTreeNode Tree { get; private set; } = PieceTreeNode.Empty();
        public PieceAliasTable<AliasPose> Aliases => _aliases;

        private PieceCatalog()
        {
            var go = new GameObject("MapEditorCatalog");
            go.SetActive(false);
            Object.DontDestroyOnLoad(go);
            Root = go.transform;
        }

        public bool TryGet(string pieceId, out PieceTemplate t)
        {
            t = null;
            if (pieceId == null) return false;
            if (_byId.TryGetValue(pieceId, out t)) return true;
            if (_aliasTemplates.TryGetValue(pieceId, out t)) return true;
            if (!_aliases.TryResolve(pieceId, out var e) || !_byId.TryGetValue(e.Target, out var canonical)) return false;
            var info = canonical.Info.CloneWith(canonical.Info.Id, e.Payload.Rotation, e.Payload.Scale);
            info.DefaultSurface = e.Payload.Surface;
            t = new PieceTemplate { Info = info, Prototype = canonical.Prototype };
            _aliasTemplates[pieceId] = t;
            return true;
        }

        public bool Contains(string pieceId) => _byId.ContainsKey(pieceId);

        internal void Add(PieceTemplate t)
        {
            _byId.Add(t.Info.Id, t);
            _all.Add(t.Info);
        }

        internal bool AddAlias(string alias, string target, Quaternion rotation, Vector3 scale, string surface) =>
            !_byId.ContainsKey(alias) && _aliases.Add(alias, target, new AliasPose { Rotation = rotation, Scale = scale, Surface = surface });

        /// <summary>Fills each piece's <see cref="PieceInfo.Aliases"/>, builds <see cref="Tree"/> and marks the catalog ready.</summary>
        internal void MarkReady()
        {
            _all.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var byTarget = _aliases.Sorted().GroupBy(kv => kv.Value.Target).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList());
            foreach (var info in _all)
                info.Aliases = byTarget.TryGetValue(info.Id, out var list) ? list : (IReadOnlyList<string>)System.Array.Empty<string>();
            Tree = PieceTreeLayout.Build(_all.Select(i => new PieceTreeItem
            {
                Id = i.Id, Family = i.Family, ShapeCode = i.ShapeCode, ShapeLabel = i.ShapeLabel, Usage = i.Usage,
                ScaleKey = i.ScaleKey, Mesh = i.Mesh, Level = i.SourceLevel, Instances = i.InstanceCount, IsScenery = i.Family == PieceFamilies.Scenery,
            }));
            IsReady = true;
        }

        /// <summary>Destroys every prototype and empties the catalog (used when a harvest is aborted).</summary>
        internal void Clear()
        {
            for (int i = Root.childCount - 1; i >= 0; i--) Object.DestroyImmediate(Root.GetChild(i).gameObject);
            _byId.Clear();
            _all.Clear();
            _aliases.Clear();
            _aliasTemplates.Clear();
            ObstacleCatalog.Clear();
            Tree = PieceTreeNode.Empty();
            IsReady = false;
        }
    }
}
