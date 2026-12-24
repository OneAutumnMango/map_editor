using System.Collections.Generic;
using MapEditor.Format.Catalog;

namespace MapEditor.Catalog
{
    public interface IPieceCatalog
    {
        /// <summary>Canonical ids and old ids (aliases). An alias gives a template whose info keeps the canonical
        /// id but the old instance's native rotation and scale, so old maps build exactly as before.</summary>
        bool TryGet(string pieceId, out PieceTemplate t);
        IReadOnlyList<PieceInfo> All { get; }
        bool IsReady { get; }
        /// <summary>Palette tree (root node): Family &gt; shape code &gt; usage + scale &gt; source track; Scenery &gt; biome &gt; group.</summary>
        PieceTreeNode Tree { get; }
    }
}
