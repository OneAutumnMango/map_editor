using System;
using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MenuListsTests
    {
        private static HashSet<string> Taken(params string[] names) =>
            new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        [Fact]
        public void UniqueName_FreeName_ReturnsTrimmedAndAdds()
        {
            var taken = Taken();
            Assert.Equal("Loop", MenuLists.UniqueName("  Loop  ", "id", taken));
            Assert.Contains("loop", taken);
        }

        [Fact]
        public void UniqueName_ClashesWithStock_AppendsSuffix()
        {
            Assert.Equal("snake (2)", MenuLists.UniqueName("snake", "x", Taken("Snake")));
        }

        [Fact]
        public void UniqueName_RepeatedClash_CountsUp()
        {
            Assert.Equal("A (3)", MenuLists.UniqueName("A", "x", Taken("A", "A (2)")));
        }

        [Fact]
        public void UniqueName_Blank_UsesFallback()
        {
            Assert.Equal("my-id", MenuLists.UniqueName("   ", "my-id", new HashSet<string>()));
            Assert.Equal("my-id", MenuLists.UniqueName(null, "my-id", new HashSet<string>()));
        }

        [Fact]
        public void Paging_FiveRows_NoMore()
        {
            var s = MenuLists.Page(5, 5, 0);
            Assert.Equal(0, s.Start);
            Assert.Equal(5, s.Length);
            Assert.Equal(1, s.PageCount);
            Assert.False(s.HasMore);
        }

        [Fact]
        public void Paging_SixRows_TwoPages()
        {
            var s = MenuLists.Page(6, 5, 1);
            Assert.Equal(5, s.Start);
            Assert.Equal(1, s.Length);
            Assert.Equal(2, s.PageCount);
            Assert.True(s.HasMore);
        }

        [Fact]
        public void Paging_WrapsForwardAndBack()
        {
            Assert.Equal(0, MenuLists.Page(6, 5, 2).Page);
            Assert.Equal(1, MenuLists.Page(6, 5, -1).Page);
        }

        [Fact]
        public void Paging_Empty()
        {
            var s = MenuLists.Page(0, 5, 3);
            Assert.Equal(0, s.Page);
            Assert.Equal(0, s.Length);
            Assert.Equal(1, s.PageCount);
        }

        [Fact]
        public void Paging_BadSize_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => MenuLists.Page(3, 0, 0));
        }
    }
}
