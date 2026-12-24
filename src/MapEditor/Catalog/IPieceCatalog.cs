using System.Collections.Generic;

namespace MapEditor.Catalog
{
    public interface IPieceCatalog
    {
        bool TryGet(string pieceId, out PieceTemplate t);
        IReadOnlyList<PieceInfo> All { get; }
        bool IsReady { get; }
    }
}
