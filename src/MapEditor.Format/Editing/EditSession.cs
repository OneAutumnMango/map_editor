using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MapEditor.Format.Editing
{
    /// <summary>
    /// The map being edited, with selection, clipboard and history. All document changes go through
    /// <see cref="Execute"/>; the document is edited in place.
    /// </summary>
    public sealed class EditSession
    {
        /// <summary>Longest gap, in seconds, between two moves of a piece that still undo as one.</summary>
        public const double MergeWindow = 0.5;

        private readonly Func<double> _clock;
        private readonly UndoStack _history = new UndoStack();
        private readonly List<PieceRef> _clipboard = new List<PieceRef>();
        private SetPose _mergeTarget;
        private double _mergeTime;
        private int? _selected;

        /// <param name="doc">The document to edit.</param>
        /// <param name="clock">Monotonic time in seconds; defaults to a stopwatch.</param>
        public EditSession(MapDocument doc, Func<double> clock = null)
        {
            Doc = doc ?? throw new ArgumentNullException(nameof(doc));
            if (clock == null)
            {
                var watch = Stopwatch.StartNew();
                clock = () => watch.Elapsed.TotalSeconds;
            }
            _clock = clock;
        }

        public MapDocument Doc { get; }

        /// <summary>Selected piece index. Out-of-range values clear it; inserts and removals keep it on its piece.</summary>
        public int? Selected
        {
            get => _selected;
            set => _selected = value >= 0 && value < Doc.Pieces.Count ? value : null;
        }

        public IReadOnlyList<PieceRef> Clipboard => _clipboard;

        /// <summary>True once anything has changed since construction or <see cref="MarkSaved"/>.</summary>
        public bool Dirty { get; private set; }

        /// <summary>Raised once per change, after the whole command has been applied.</summary>
        public event Action<EditChange> Changed;

        /// <summary>Puts a snapshot of the selected piece on the clipboard. False when nothing is selected.</summary>
        public bool Copy()
        {
            if (Selected == null) return false;
            _clipboard.Clear();
            _clipboard.Add(Copies.Of(Doc.Pieces[Selected.Value]));
            return true;
        }

        public void Execute(IEditCommand c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            var changes = new List<EditChange>();
            c.Do(Doc, changes);
            if (changes.Count == 0) return;

            var move = c as SetPose;
            double now = _clock();
            if (move != null && _mergeTarget != null && move.Index == _mergeTarget.Index && now - _mergeTime <= MergeWindow)
            {
                _mergeTarget.Absorb(move);
            }
            else
            {
                _history.Push(c);
                _mergeTarget = move;
            }
            _mergeTime = now;
            Commit(changes);
        }

        public bool Undo()
        {
            var c = _history.Undo();
            if (c == null) return false;
            var changes = new List<EditChange>();
            c.Undo(Doc, changes);
            _mergeTarget = null;
            Commit(changes);
            return true;
        }

        public bool Redo()
        {
            var c = _history.Redo();
            if (c == null) return false;
            var changes = new List<EditChange>();
            c.Do(Doc, changes);
            _mergeTarget = null;
            Commit(changes);
            return true;
        }

        /// <summary>Call after writing the document to disk.</summary>
        public void MarkSaved()
        {
            Dirty = false;
            _mergeTarget = null; // the next move must be its own undo step back to the saved state
        }

        /// <summary>Marks the document unsaved after a change made outside the history. Raises no <see cref="Changed"/>.</summary>
        public void MarkDirty() => Dirty = true;

        private void Commit(List<EditChange> changes)
        {
            Dirty = true;
            foreach (var change in changes) FollowSelection(change);
            foreach (var change in changes) Changed?.Invoke(change);
        }

        private void FollowSelection(EditChange change)
        {
            if (_selected == null) return;
            if (change.Kind == EditChangeKind.Added)
            {
                foreach (int i in change.Indexes) // ascending, final positions
                    if (i <= _selected) _selected++;
            }
            else if (change.Kind == EditChangeKind.Removed)
            {
                for (int n = change.Indexes.Count - 1; n >= 0; n--)
                {
                    int i = change.Indexes[n];
                    if (i == _selected) { _selected = null; return; }
                    if (i < _selected) _selected--;
                }
            }
        }
    }
}
