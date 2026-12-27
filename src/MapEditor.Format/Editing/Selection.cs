using System;
using System.Collections.Generic;
using System.Linq;

namespace MapEditor.Format.Editing
{
    /// <summary>The map markers the selection can hold besides pieces.</summary>
    public enum MarkerKind { Start, Finish }

    /// <summary>
    /// The selected pieces of an <see cref="EditSession"/>, by index, and the selected Start / Finish markers. The
    /// primary is the piece added last. Out-of-range indexes and markers the map does not have are ignored; inserts
    /// and removals keep the selection on its pieces.
    /// </summary>
    public sealed class Selection
    {
        // Reserved entries of _order for the markers; piece indexes are never negative.
        private const int StartEntry = -1, FinishEntry = -2;

        private readonly Func<int> _pieceCount;
        private readonly Func<MarkerKind, bool> _hasMarker;
        private readonly List<int> _order = new List<int>(); // in the order added: last = most recent

        internal Selection(Func<int> pieceCount, Func<MarkerKind, bool> hasMarker = null)
        {
            _pieceCount = pieceCount;
            _hasMarker = hasMarker ?? (_ => false);
        }

        /// <summary>The selected piece added last (markers never are the primary).</summary>
        public int? Primary
        {
            get
            {
                for (int n = _order.Count - 1; n >= 0; n--) if (_order[n] >= 0) return _order[n];
                return null;
            }
        }

        /// <summary>The selected piece indexes, ascending (a snapshot). Markers are not included.</summary>
        public IReadOnlyList<int> Indexes
        {
            get
            {
                var sorted = _order.Where(i => i >= 0).ToArray();
                Array.Sort(sorted);
                return sorted;
            }
        }

        /// <summary>Selected pieces (markers not counted; see <see cref="Total"/>).</summary>
        public int Count => _order.Count(i => i >= 0);

        /// <summary>Everything selected: pieces and markers.</summary>
        public int Total => _order.Count;

        /// <summary>The selected markers, Start before Finish (a snapshot).</summary>
        public IReadOnlyList<MarkerKind> Markers
        {
            get
            {
                var list = new List<MarkerKind>(2);
                if (_order.Contains(StartEntry)) list.Add(MarkerKind.Start);
                if (_order.Contains(FinishEntry)) list.Add(MarkerKind.Finish);
                return list;
            }
        }

        /// <summary>The marker selected last, or null when no marker is selected.</summary>
        public MarkerKind? LastMarker
        {
            get
            {
                for (int n = _order.Count - 1; n >= 0; n--) if (_order[n] < 0) return KindOf(_order[n]);
                return null;
            }
        }

        public bool Contains(int i) => i >= 0 && _order.Contains(i);

        public bool Contains(MarkerKind m) => _order.Contains(Entry(m));

        /// <summary>Raised after the selected indexes, markers or the primary change.</summary>
        public event Action Changed;

        /// <summary>Selects only <paramref name="i"/>.</summary>
        public void Set(int i)
        {
            if (!InRange(i)) return;
            SetEntry(i);
        }

        /// <summary>Selects only marker <paramref name="m"/> (ignored when the map has no such marker).</summary>
        public void Set(MarkerKind m)
        {
            if (!_hasMarker(m)) return;
            SetEntry(Entry(m));
        }

        /// <summary>Adds <paramref name="i"/> as the primary, or removes it.</summary>
        public void Toggle(int i)
        {
            if (!InRange(i)) return;
            ToggleEntry(i);
        }

        /// <summary>Adds or removes marker <paramref name="m"/> (adding is ignored when the map has no such marker).</summary>
        public void Toggle(MarkerKind m)
        {
            int e = Entry(m);
            if (!_order.Contains(e) && !_hasMarker(m)) return;
            ToggleEntry(e);
        }

        /// <summary>Selects every piece and every marker the map has; the last piece is the primary.</summary>
        public void SelectAll()
        {
            var want = new List<int>();
            if (_hasMarker(MarkerKind.Start)) want.Add(StartEntry);
            if (_hasMarker(MarkerKind.Finish)) want.Add(FinishEntry);
            int n = _pieceCount();
            for (int i = 0; i < n; i++) want.Add(i);
            if (want.SequenceEqual(_order)) return;
            _order.Clear();
            _order.AddRange(want);
            Notify();
        }

        /// <summary>
        /// Selects these pieces and markers at once (<paramref name="add"/>: on top of the current selection), with one
        /// <see cref="Changed"/>. The last piece added is the primary.
        /// </summary>
        public void SetMany(IEnumerable<int> pieces, IEnumerable<MarkerKind> markers, bool add)
        {
            var want = add ? new List<int>(_order) : new List<int>();
            var have = new HashSet<int>(want);
            foreach (var m in markers)
                if (_hasMarker(m) && have.Add(Entry(m))) want.Add(Entry(m));
            foreach (int i in pieces)
                if (InRange(i) && have.Add(i)) want.Add(i);
            if (want.SequenceEqual(_order)) return;
            _order.Clear();
            _order.AddRange(want);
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
        /// Moves the indexes along with an insert or removal, and drops markers the map no longer has. True when
        /// anything moved or dropped; the caller then calls <see cref="Notify"/> once the whole edit has been followed.
        /// </summary>
        internal bool Follow(EditChange change)
        {
            bool moved = false;
            if (change.Kind == EditChangeKind.Added)
            {
                foreach (int i in change.Indexes) // ascending, final positions
                    for (int n = 0; n < _order.Count; n++)
                        if (_order[n] >= 0 && i <= _order[n]) { _order[n]++; moved = true; }
            }
            else if (change.Kind == EditChangeKind.Removed)
            {
                for (int r = change.Indexes.Count - 1; r >= 0; r--)
                {
                    int i = change.Indexes[r];
                    if (_order.Remove(i)) moved = true;
                    for (int n = 0; n < _order.Count; n++)
                        if (_order[n] >= 0 && i < _order[n]) { _order[n]--; moved = true; }
                }
            }
            else if (change.Kind == EditChangeKind.MarkersChanged || change.Kind == EditChangeKind.Reset)
            {
                foreach (var m in new[] { MarkerKind.Start, MarkerKind.Finish })
                    if (!_hasMarker(m) && _order.Remove(Entry(m))) moved = true;
            }
            return moved;
        }

        private void SetEntry(int e)
        {
            if (_order.Count == 1 && _order[0] == e) return;
            _order.Clear();
            _order.Add(e);
            Notify();
        }

        private void ToggleEntry(int e)
        {
            if (!_order.Remove(e)) _order.Add(e);
            Notify();
        }

        private static int Entry(MarkerKind m) => m == MarkerKind.Start ? StartEntry : FinishEntry;
        private static MarkerKind KindOf(int e) => e == StartEntry ? MarkerKind.Start : MarkerKind.Finish;

        private bool InRange(int i) => i >= 0 && i < _pieceCount();
    }
}
