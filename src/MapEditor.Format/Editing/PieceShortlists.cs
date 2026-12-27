using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Catalog;

namespace MapEditor.Format.Editing
{
    /// <summary>The palette's Favourites and Recent lists, each kept in one config string of piece ids.</summary>
    public static class PieceShortlists
    {
        public const int MaxRecent = 12;
        private const char Separator = '|';

        public static List<string> Parse(string csv) =>
            (csv ?? "").Split(Separator).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();

        /// <summary><paramref name="id"/> first, the rest after it, at most <see cref="MaxRecent"/>.</summary>
        public static string PushRecent(string csv, string id)
        {
            var ids = Parse(csv);
            ids.Remove(id);
            ids.Insert(0, id);
            return Join(ids.Take(MaxRecent));
        }

        /// <summary>Removes <paramref name="id"/> if listed, else appends it.</summary>
        public static string Toggle(string csv, string id)
        {
            var ids = Parse(csv);
            if (!ids.Remove(id)) ids.Add(id);
            return Join(ids);
        }

        /// <summary>A palette tree branch listing the ids in their stored order; ids not in the catalog are left out.</summary>
        public static PieceTreeNode Branch(string name, string csv, Func<string, bool> known)
        {
            var node = new PieceTreeNode(name, name);
            node._pieceIds.AddRange(Parse(csv).Where(known));
            node.Count = node._pieceIds.Count;
            return node;
        }

        private static string Join(IEnumerable<string> ids) => string.Join(Separator.ToString(), ids);
    }
}
