namespace MapEditor.Menu
{
    /// <summary>The Edit Map screen. A stub for now: it never opens.</summary>
    public static class EditMapScreen
    {
        public static bool IsOpen => false;

        public static void Open() => Plugin.Log.LogInfo("[Menu] the Edit Map screen is not built yet");

        public static void Close() { }
    }
}
