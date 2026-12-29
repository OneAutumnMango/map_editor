using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MapMaker.Format.Editing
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
        private IEditCommand _mergeTarget;
        private double _mergeTime;
        private bool _gesture;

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
            Selection = new Selection(() => Doc.Pieces.Count, m => GroupEdits.MarkerPose(Doc.Markers, m) != null);
        }

        public MapDocument Doc { get; }

        /// <summary>The selected pieces.</summary>
        public Selection Selection { get; }

        public IReadOnlyList<PieceRef> Clipboard => _clipboard;

        /// <summary>The copies the repeat step (Ctrl+R) continues from.</summary>
        public RepeatTrail Repeats { get; } = new RepeatTrail();

        /// <summary>True once anything has changed since construction or <see cref="MarkSaved"/>.</summary>
        public bool Dirty { get; private set; }

        /// <summary>Raised once per change, after the whole command has been applied.</summary>
        public event Action<EditChange> Changed;

        /// <summary>Puts a snapshot of the selected pieces, in index order, on the clipboard. False when nothing is selected.</summary>
        public bool Copy()
        {
            if (Selection.Count == 0) return false;
            _clipboard.Clear();
            foreach (int i in Selection.Indexes) _clipboard.Add(Copies.Of(Doc.Pieces[i]));
            return true;
        }

        public void Execute(IEditCommand c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            var changes = new List<EditChange>();
            c.Do(Doc, changes);
            if (changes.Count == 0) return;

            double now = _clock();
            if ((!_gesture && now - _mergeTime > MergeWindow) || !TryMerge(_mergeTarget, c))
            {
                _history.Push(c);
                _mergeTarget = c;
            }
            _mergeTime = now;
            Commit(changes);
        }

        /// <summary>
        /// Starts a gesture (a drag): until <see cref="EndGesture"/>, commands that can merge undo as one step however
        /// long the pauses between them. The first one never merges into a command made before the gesture.
        /// </summary>
        public void BeginGesture()
        {
            _gesture = true;
            _mergeTarget = null;
        }

        /// <summary>True between <see cref="BeginGesture"/> and <see cref="EndGesture"/>.</summary>
        public bool InGesture => _gesture;

        /// <summary>Ends the gesture; the next command is its own undo step.</summary>
        public void EndGesture()
        {
            _gesture = false;
            _mergeTarget = null;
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

        // Quick consecutive moves of the same piece, of the same markers, or of the same set of pieces (and markers),
        // and value changes to the surface presets, undo as one step.
        private static bool TryMerge(IEditCommand target, IEditCommand next)
        {
            if (target is SetPose move && next is SetPose nextMove && move.Index == nextMove.Index)
            {
                move.Absorb(nextMove);
                return true;
            }
            if (target is SetMarkers markers && next is SetMarkers nextMarkers) return markers.TryAbsorb(nextMarkers);
            if (target is SetSurfacePresets presets && next is SetSurfacePresets nextPresets) return presets.TryAbsorb(nextPresets);
            return target is Batch batch && next is Batch nextBatch && batch.TryAbsorb(nextBatch);
        }

        private void Commit(List<EditChange> changes)
        {
            Dirty = true;
            bool moved = false;
            foreach (var change in changes) moved |= Selection.Follow(change);
            foreach (var change in changes) Changed?.Invoke(change);
            if (moved) Selection.Notify(); // after Changed, so listeners see the scene already in step
        }
    }
}
