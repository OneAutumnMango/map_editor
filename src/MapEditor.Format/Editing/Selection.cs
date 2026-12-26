using System;
using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>
    /// The selected pieces of an <see cref="EditSession"/>, by index. The primary is the one added last.
    /// Out-of-range indexes are ignored; inserts and removals keep the selection on its pieces.
    /// </summary>
    public sealed class Selection
    {
        private readonly Func<int> _pieceCount;
        private readonly List<int> _order = new List<int>(); // in the order added: primary last

        internal Selection(Func<int> pieceCount) => _pieceCount = pieceCount;

        public int? Primary => _order.Count == 0 ? (int?)null : _order[_order.Count - 1];

        /// <summary>The selected indexes, ascending (a snapshot).</summary>
        public IReadOnlyList<int> Indexes
        {
            get
            {
                var sorted = _order.ToArray();
                Array.Sort(sorted);
                return sorted;
            }
        }

        public int Count => _order.Count;

        public bool Contains(int i) => _order.Contains(i);

        /// <summary>Raised after the selected indexes or the primary change.</summary>
        public event Action Changed;

        /// <summary>Selects only <paramref name="i"/>.</summary>
        public void Set(int i)
        {
            if (!InRange(i) || (_order.Count == 1 && _order[0] == i)) return;
            _order.Clear();
            _order.Add(i);
            Notify();
        }

        /// <summary>Adds <paramref name="i"/> as the primary, or removes it.</summary>
        public void Toggle(int i)
        {
            if (!InRange(i)) return;
            if (!_order.Remove(i)) _order.Add(i);
            Notify();
        }

        /// <summary>Selects every piece; the last one is the primary.</summary>
        public void SelectAll()
        {
            int n = _pieceCount();
            bool same = _order.Count == n && (n == 0 || Primary == n - 1);
            if (same) return;
            _order.Clear();
            for (int i = 0; i < n; i++) _order.Add(i);
            Notify();
        }

        public void Clear()
        {
            if (_order.Count == 0) return;
            _order.Clear();
            Notify();
        }

        internal void Notify() => Changed?.Invoke();

        /// <summary>
        /// Moves the indexes along with an insert or removal. True when anything moved or dropped; the caller
        /// then calls <see cref="Notify"/> once the whole edit has been followed.
        /// </summary>
        internal bool Follow(EditChange change)
        {
            bool moved = false;
            if (change.Kind == EditChangeKind.Added)
            {
                foreach (int i in change.Indexes) // ascending, final positions
                    for (int n = 0; n < _order.Count; n++)
                        if (i <= _order[n]) { _order[n]++; moved = true; }
            }
            else if (change.Kind == EditChangeKind.Removed)
            {
                for (int r = change.Indexes.Count - 1; r >= 0; r--)
                {
                    int i = change.Indexes[r];
                    if (_order.Remove(i)) moved = true;
                    for (int n = 0; n < _order.Count; n++)
                        if (i < _order[n]) { _order[n]--; moved = true; }
                }
            }
            return moved;
        }

        private bool InRange(int i) => i >= 0 && i < _pieceCount();
    }
}
