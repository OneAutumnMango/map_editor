using System;
using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>One page of a list shown in the menu.</summary>
    public readonly struct PageSlice
    {
        public PageSlice(int start, int length, int page, int pageCount)
        {
            Start = start;
            Length = length;
            Page = page;
            PageCount = pageCount;
        }

        public int Start { get; }
        public int Length { get; }
        public int Page { get; }
        public int PageCount { get; }
        public bool HasMore => PageCount > 1;
    }

    /// <summary>List helpers for the level select: unique names and paging.</summary>
    public static class MenuLists
    {
        /// <summary>
        /// The trimmed name (or the fallback if blank), suffixed " (2)", " (3)"... until it is not in
        /// <paramref name="taken"/> by that set's comparer. The result is added to the set.
        /// </summary>
        public static string UniqueName(string name, string fallback, ISet<string> taken)
        {
            var root = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
            var result = root;
            for (var n = 2; !taken.Add(result); n++)
                result = $"{root} ({n})";
            return result;
        }

        /// <summary>The requested page of <paramref name="count"/> rows; the page index wraps both ways.</summary>
        public static PageSlice Page(int count, int pageSize, int page)
        {
            if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
            var pageCount = Math.Max(1, count / pageSize + (count % pageSize > 0 ? 1 : 0));
            var wrapped = (page % pageCount + pageCount) % pageCount;
            var start = wrapped * pageSize;
            return new PageSlice(start, Math.Min(pageSize, count - start), wrapped, pageCount);
        }
    }
}
