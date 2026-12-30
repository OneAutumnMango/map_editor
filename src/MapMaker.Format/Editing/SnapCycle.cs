using System;
using System.Collections.Generic;

namespace MapMaker.Format.Editing
{
    /// <summary>Which of the ranked <see cref="SnapChoice"/>s is shown, stepped through with the cycle key.</summary>
    public sealed class SnapCycle
    {
        public IReadOnlyList<SnapChoice> Choices { get; private set; } = Array.Empty<SnapChoice>();
        /// <summary>-1: nothing shown.</summary>
        public int Index { get; private set; } = -1;
        public SnapChoice? Current => Index >= 0 && Index < Choices.Count ? Choices[Index] : (SnapChoice?)null;

        /// <summary>Takes a new list, showing its first choice only if that one is automatic.</summary>
        public void Reset(IReadOnlyList<SnapChoice> choices)
        {
            Choices = choices ?? Array.Empty<SnapChoice>();
            Index = Choices.Count > 0 && Choices[0].Auto ? 0 : -1;
        }

        /// <summary>Shows the next choice, wrapping; false if there is none.</summary>
        public bool Next()
        {
            if (Choices.Count == 0) return false;
            Index = (Index + 1) % Choices.Count;
            return true;
        }
    }
}
