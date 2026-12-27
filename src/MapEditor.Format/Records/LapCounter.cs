using System.Collections.Generic;

namespace MapEditor.Format.Records
{
    /// <summary>Counts each player's finish line crossings on a multi-lap map.</summary>
    public class LapCounter
    {
        private readonly Dictionary<int, int> _done = new Dictionary<int, int>();

        /// <summary>
        /// True means let the game finish; false means <paramref name="lapNowStarting"/> begins (0 when true).
        /// A crossing with checkpoints missing is not counted: the game refuses it itself.
        /// </summary>
        public bool OnFinishCrossed(int player, int laps, bool allCheckpointsPassed, out int lapNowStarting)
        {
            lapNowStarting = 0;
            if (!allCheckpointsPassed) return true;
            _done.TryGetValue(player, out int done);
            _done[player] = ++done;
            if (done >= laps) return true;
            lapNowStarting = done + 1;
            return false;
        }

        public void Reset() => _done.Clear();
    }
}
