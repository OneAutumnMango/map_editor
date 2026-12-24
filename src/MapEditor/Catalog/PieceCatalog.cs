using System.Collections.Generic;
using UnityEngine;

namespace MapEditor.Catalog
{
    /// <summary>In-memory catalog of harvested pieces. Prototypes live under an inactive DontDestroyOnLoad root.</summary>
    public class PieceCatalog : IPieceCatalog
    {
        private static PieceCatalog _instance;
        public static PieceCatalog Instance => _instance ?? (_instance = new PieceCatalog());

        private readonly Dictionary<string, PieceTemplate> _byId = new Dictionary<string, PieceTemplate>();
        private readonly List<PieceInfo> _all = new List<PieceInfo>();

        /// <summary>Inactive parent of every prototype (and of temporary harvest clones).</summary>
        public Transform Root { get; }

        public bool IsReady { get; private set; }
        public IReadOnlyList<PieceInfo> All => _all;
        public int Count => _all.Count;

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
            return pieceId != null && _byId.TryGetValue(pieceId, out t);
        }

        public bool Contains(string pieceId) => _byId.ContainsKey(pieceId);

        internal void Add(PieceTemplate t)
        {
            _byId.Add(t.Info.Id, t);
            _all.Add(t.Info);
        }

        internal void MarkReady() => IsReady = true;

        /// <summary>Destroys every prototype and empties the catalog (used when a harvest is aborted).</summary>
        internal void Clear()
        {
            for (int i = Root.childCount - 1; i >= 0; i--) Object.DestroyImmediate(Root.GetChild(i).gameObject);
            _byId.Clear();
            _all.Clear();
            IsReady = false;
        }
    }
}
