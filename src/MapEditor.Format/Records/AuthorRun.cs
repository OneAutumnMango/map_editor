namespace MapEditor.Format.Records
{
    /// <summary>
    /// The author run is the time to beat, with its ghost. Only Validate sets it: a faster validation of the same
    /// layout replaces it, a slower one changes nothing.
    /// </summary>
    public static class AuthorRun
    {
        public static bool Beats(MapDocument d, int ms) => ms > 0 && (!Medals.HasAuthorTime(d) || ms < d.AuthorTimeMs);
    }
}
