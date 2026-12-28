namespace MapEditor.Format.Sync
{
    /// <summary>
    /// The level select sends a position in the host's list (stock levels, the host's maps, random, locked); a
    /// client's list has no maps.
    /// </summary>
    public static class LevelIndex
    {
        /// <summary>The client's position for <paramref name="hostIndex"/>, or -1 for one of the host's maps.</summary>
        public static int ToClient(int hostIndex, int stockCount, int hostCustomCount)
        {
            if (hostIndex < stockCount) return hostIndex;
            return hostIndex < stockCount + hostCustomCount ? -1 : hostIndex - hostCustomCount;
        }
    }
}
