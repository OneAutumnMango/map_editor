using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Format.Editing
{
    public enum EditChangeKind { Added, Removed, Updated, MarkersChanged, MetaChanged, Reset, PresetsChanged }

    /// <summary>
    /// One change to the document. <see cref="Indexes"/> are piece indexes in ascending order (empty for markers,
    /// metadata and surface presets). For <see cref="EditChangeKind.Removed"/> they are the positions the pieces had before removal,
    /// otherwise their positions after the change.
    /// </summary>
    public readonly struct EditChange
    {
        public EditChangeKind Kind { get; }
        public IReadOnlyList<int> Indexes { get; }

        public EditChange(EditChangeKind kind, params int[] indexes)
        {
            Kind = kind;
            Indexes = indexes;
        }
    }

    /// <summary>An undoable edit. A command that reports no changes is not recorded.</summary>
    public interface IEditCommand
    {
        void Do(MapDocument d, List<EditChange> ch);
        void Undo(MapDocument d, List<EditChange> ch);
    }

    /// <summary>
    /// Several commands as one undo step. When every change is of one kind they are reported as a single
    /// <see cref="EditChange"/>; a mix of kinds is reported change by change.
    /// </summary>
    public sealed class Batch : IEditCommand
    {
        private readonly IEditCommand[] _commands;
        private readonly List<IEditCommand> _applied = new List<IEditCommand>(); // those that changed something

        public Batch(IReadOnlyList<IEditCommand> commands) =>
            _commands = (commands ?? throw new ArgumentNullException(nameof(commands))).ToArray();

        public IReadOnlyList<IEditCommand> Commands => _commands;

        public void Do(MapDocument d, List<EditChange> ch)
        {
            _applied.Clear();
            var raw = new List<EditChange>();
            try
            {
                foreach (var c in _commands)
                {
                    int before = raw.Count;
                    c.Do(d, raw);
                    if (raw.Count > before) _applied.Add(c);
                }
            }
            catch
            {
                for (int i = _applied.Count - 1; i >= 0; i--) _applied[i].Undo(d, new List<EditChange>());
                _applied.Clear();
                throw;
            }
            Combine(raw, ch);
        }

        public void Undo(MapDocument d, List<EditChange> ch)
        {
            var raw = new List<EditChange>();
            int i = _applied.Count - 1;
            try
            {
                for (; i >= 0; i--) _applied[i].Undo(d, raw);
            }
            catch
            {
                for (i++; i < _applied.Count; i++) _applied[i].Do(d, new List<EditChange>());
                throw;
            }
            Combine(raw, ch);
        }

        /// <summary>
        /// Takes over the end poses of <paramref name="next"/> when both only move the same pieces (and, with at most
        /// one <see cref="SetMarkers"/> each, the same markers).
        /// </summary>
        internal bool TryAbsorb(Batch next)
        {
            if (!MovesOnly || !next.MovesOnly) return false;
            var mine = _commands.OfType<SetPose>().ToList();
            var theirs = next._commands.OfType<SetPose>().ToList();
            if (!new HashSet<int>(mine.Select(m => m.Index)).SetEquals(theirs.Select(m => m.Index))) return false;
            var myMarkers = _commands.OfType<SetMarkers>().FirstOrDefault();
            var theirMarkers = next._commands.OfType<SetMarkers>().FirstOrDefault();
            if ((myMarkers == null) != (theirMarkers == null)) return false;
            if (myMarkers != null && !myMarkers.SameMarkers(theirMarkers)) return false;
            foreach (var m in mine) m.Absorb(theirs.Last(t => t.Index == m.Index));
            myMarkers?.TryAbsorb(theirMarkers);
            return true;
        }

        private bool MovesOnly => _commands.Length > 0 && _commands.All(c => c is SetPose || c is SetMarkers) &&
                                  _commands.Count(c => c is SetMarkers) <= 1;

        // Each raw change is relative to the document as it was at that step; the combined one must follow the
        // EditChange rules for the batch as a whole.
        private static void Combine(List<EditChange> raw, List<EditChange> ch)
        {
            if (raw.Count == 0 || raw.Any(c => c.Kind != raw[0].Kind))
            {
                ch.AddRange(raw);
                return;
            }
            var kind = raw[0].Kind;
            var indexes = new SortedSet<int>();
            foreach (var change in raw)
            {
                if (kind == EditChangeKind.Removed)
                {
                    var earlier = indexes.ToArray();
                    // Highest first, so the change's own positions do not shift each other.
                    foreach (int index in change.Indexes.Reverse())
                    {
                        int original = index;
                        foreach (int gone in earlier)
                            if (gone <= original) original++;
                        indexes.Add(original);
                    }
                }
                else if (kind == EditChangeKind.Added)
                {
                    foreach (int index in change.Indexes) // ascending final positions
                    {
                        var shifted = indexes.Select(i => i >= index ? i + 1 : i).ToList();
                        indexes = new SortedSet<int>(shifted) { index };
                    }
                }
                else indexes.UnionWith(change.Indexes);
            }
            ch.Add(new EditChange(kind, indexes.ToArray()));
        }
    }

    /// <summary>Appends a piece, or inserts it at <c>at</c>. Ignored when the map is full.</summary>
    public sealed class AddPiece : IEditCommand
    {
        private readonly PieceRef _piece;
        private readonly int? _at;
        private PieceRef _added; // the same object again on redo (RepeatTrail knows pieces by identity)
        private int _index;

        public AddPiece(PieceRef p, int? at)
        {
            _piece = Copies.Of(p ?? throw new ArgumentNullException(nameof(p)));
            _at = at;
        }

        public void Do(MapDocument d, List<EditChange> ch)
        {
            if (d.Pieces.Count >= MapSerializer.MaxPieces) return;
            _index = _at ?? d.Pieces.Count;
            d.Pieces.Insert(_index, _added ?? (_added = Copies.Of(_piece)));
            ch.Add(new EditChange(EditChangeKind.Added, _index));
        }

        public void Undo(MapDocument d, List<EditChange> ch)
        {
            d.Pieces.RemoveAt(_index);
            ch.Add(new EditChange(EditChangeKind.Removed, _index));
        }
    }

    public sealed class RemovePiece : IEditCommand
    {
        private readonly int _index;
        private PieceRef _removed;

        public RemovePiece(int index) => _index = index;

        public void Do(MapDocument d, List<EditChange> ch)
        {
            _removed = d.Pieces[_index];
            d.Pieces.RemoveAt(_index);
            ch.Add(new EditChange(EditChangeKind.Removed, _index));
        }

        public void Undo(MapDocument d, List<EditChange> ch)
        {
            d.Pieces.Insert(_index, _removed);
            ch.Add(new EditChange(EditChangeKind.Added, _index));
        }
    }

    /// <summary>Moves or rotates a piece. The session merges quick consecutive ones into one undo step.</summary>
    public sealed class SetPose : IEditCommand
    {
        private readonly Pose _before;
        private Pose _after;

        public int Index { get; }

        public SetPose(int index, Pose before, Pose after)
        {
            Index = index;
            _before = Copies.Of(before ?? throw new ArgumentNullException(nameof(before)));
            _after = Copies.Of(after ?? throw new ArgumentNullException(nameof(after)));
        }

        internal void Absorb(SetPose next) => _after = next._after;

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private void Apply(MapDocument d, Pose pose, List<EditChange> ch)
        {
            var piece = d.Pieces[Index];
            piece.Pos = Copies.Of(pose.Pos);
            piece.Rot = Copies.Of(pose.Rot);
            ch.Add(new EditChange(EditChangeKind.Updated, Index));
        }
    }

    public sealed class SetSurface : IEditCommand
    {
        private readonly int _index;
        private readonly string _before, _after;

        private readonly bool _edges;

        /// <param name="edges">True: <see cref="PieceRef.EdgeSurface"/>, not the road's surface.</param>
        public SetSurface(int index, string before, string after, bool edges = false)
        {
            _edges = edges;
            _index = index;
            _before = before;
            _after = after;
        }

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private void Apply(MapDocument d, string surface, List<EditChange> ch)
        {
            if (_edges) d.Pieces[_index].EdgeSurface = surface;
            else d.Pieces[_index].Surface = surface;
            ch.Add(new EditChange(EditChangeKind.Updated, _index));
        }
    }

    /// <summary>Sets the text and colour of several pieces as one undo step.</summary>
    public sealed class SetStyle : IEditCommand
    {
        private readonly int[] _indexes;
        private readonly Func<PieceRef, string> _text, _color;
        private (string Text, string Color)[] _before, _after; // taken on the first Do

        /// <param name="text">The new text from the piece as it is; null leaves text alone.</param>
        /// <param name="color">As <paramref name="text"/>, for the colour.</param>
        public SetStyle(IReadOnlyList<int> indexes, Func<PieceRef, string> text, Func<PieceRef, string> color)
        {
            _indexes = (indexes ?? throw new ArgumentNullException(nameof(indexes))).Distinct().OrderBy(i => i).ToArray();
            _text = text;
            _color = color;
        }

        public void Do(MapDocument d, List<EditChange> ch)
        {
            if (_before == null)
            {
                _before = _indexes.Select(i => (d.Pieces[i].Text, d.Pieces[i].Color)).ToArray();
                _after = _indexes.Select(i => d.Pieces[i])
                    .Select(p => (_text == null ? p.Text : _text(p), _color == null ? p.Color : _color(p))).ToArray();
            }
            Apply(d, _after, ch);
        }

        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private void Apply(MapDocument d, (string Text, string Color)[] styles, List<EditChange> ch)
        {
            if (_before.SequenceEqual(_after)) return; // nothing to record
            for (int i = 0; i < _indexes.Length; i++)
            {
                d.Pieces[_indexes[i]].Text = styles[i].Text;
                d.Pieces[_indexes[i]].Color = styles[i].Color;
            }
            ch.Add(new EditChange(EditChangeKind.Updated, _indexes));
        }
    }

    /// <summary>Sets a piece's scale (the inspector's scale fields).</summary>
    public sealed class SetScale : IEditCommand
    {
        private readonly int _index;
        private readonly float[] _before, _after;

        public SetScale(int index, float[] before, float[] after)
        {
            _index = index;
            _before = Copies.Of(before ?? throw new ArgumentNullException(nameof(before)));
            _after = Copies.Of(after ?? throw new ArgumentNullException(nameof(after)));
        }

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private void Apply(MapDocument d, float[] scale, List<EditChange> ch)
        {
            d.Pieces[_index].Scale = Copies.Of(scale);
            ch.Add(new EditChange(EditChangeKind.Updated, _index));
        }
    }

    /// <summary>Sets a piece's pose and scale in one undo step (the scale tool: scaling keeps the centre, so the position moves too).</summary>
    public sealed class SetTransform : IEditCommand
    {
        private readonly int _index;
        private readonly Pose _beforePose, _afterPose;
        private readonly float[] _beforeScale, _afterScale;

        public SetTransform(int index, Pose beforePose, float[] beforeScale, Pose afterPose, float[] afterScale)
        {
            _index = index;
            _beforePose = Copies.Of(beforePose ?? throw new ArgumentNullException(nameof(beforePose)));
            _afterPose = Copies.Of(afterPose ?? throw new ArgumentNullException(nameof(afterPose)));
            _beforeScale = Copies.Of(beforeScale ?? throw new ArgumentNullException(nameof(beforeScale)));
            _afterScale = Copies.Of(afterScale ?? throw new ArgumentNullException(nameof(afterScale)));
        }

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _afterPose, _afterScale, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _beforePose, _beforeScale, ch);

        private void Apply(MapDocument d, Pose pose, float[] scale, List<EditChange> ch)
        {
            var piece = d.Pieces[_index];
            piece.Pos = Copies.Of(pose.Pos);
            piece.Rot = Copies.Of(pose.Rot);
            piece.Scale = Copies.Of(scale);
            ch.Add(new EditChange(EditChangeKind.Updated, _index));
        }
    }

    /// <summary>Sets the markers. The session merges quick consecutive ones that move the same markers into one undo step.</summary>
    public sealed class SetMarkers : IEditCommand
    {
        private readonly Markers _before;
        private Markers _after;
        // Which markers the command changes, as made: absorbing a move back to the start must not empty it.
        private readonly int _changes;

        public SetMarkers(Markers before, Markers after)
        {
            _before = Copies.Of(before ?? throw new ArgumentNullException(nameof(before)));
            _after = Copies.Of(after ?? throw new ArgumentNullException(nameof(after)));
            _changes = Changes();
        }

        /// <summary>Takes over the end markers of <paramref name="next"/> when both change the same markers.</summary>
        internal bool TryAbsorb(SetMarkers next)
        {
            if (!SameMarkers(next)) return false;
            _after = next._after;
            return true;
        }

        // Both change the same ones of Start, Finish, Podium and the checkpoints.
        internal bool SameMarkers(SetMarkers other) => _changes == other._changes;

        private int Changes() =>
            (PoseEq(_before.Start, _after.Start) ? 0 : 1) | (PoseEq(_before.Finish, _after.Finish) ? 0 : 2) |
            (PoseEq(_before.Podium, _after.Podium) ? 0 : 4) | (CheckpointsEq(_before, _after) ? 0 : 8);

        private static bool CheckpointsEq(Markers a, Markers b)
        {
            var x = a.Checkpoints ?? new List<Pose>();
            var y = b.Checkpoints ?? new List<Pose>();
            if (x.Count != y.Count) return false;
            for (int i = 0; i < x.Count; i++) if (!PoseEq(x[i], y[i])) return false;
            return true;
        }

        private static bool PoseEq(Pose a, Pose b) =>
            a == null ? b == null : b != null && ArrEq(a.Pos, b.Pos) && ArrEq(a.Rot, b.Rot);

        private static bool ArrEq(float[] a, float[] b) =>
            a == null ? b == null : b != null && a.SequenceEqual(b);

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private static void Apply(MapDocument d, Markers markers, List<EditChange> ch)
        {
            d.Markers = Copies.Of(markers);
            ch.Add(new EditChange(EditChangeKind.MarkersChanged));
        }
    }

    /// <summary>The map's editable metadata.</summary>
    public sealed class MapMeta
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Author { get; set; }
        public string Version { get; set; }
        public float DeathDepth { get; set; }
        public string Description { get; set; }
        public int Laps { get; set; }

        public static MapMeta From(MapDocument d) => new MapMeta
        {
            Name = d.Name,
            Id = d.Id,
            Author = d.Author,
            Version = d.Version,
            DeathDepth = d.DeathDepth,
            Description = d.Description,
            Laps = d.Laps,
        };

        internal MapMeta Copy() => (MapMeta)MemberwiseClone();
    }

    public sealed class SetMeta : IEditCommand
    {
        private readonly MapMeta _before, _after;

        public SetMeta(MapMeta before, MapMeta after)
        {
            _before = (before ?? throw new ArgumentNullException(nameof(before))).Copy();
            _after = (after ?? throw new ArgumentNullException(nameof(after))).Copy();
        }

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private static void Apply(MapDocument d, MapMeta m, List<EditChange> ch)
        {
            d.Name = m.Name;
            d.Id = m.Id;
            d.Author = m.Author;
            d.Version = m.Version;
            d.DeathDepth = m.DeathDepth;
            d.Description = m.Description;
            d.Laps = m.Laps;
            ch.Add(new EditChange(EditChangeKind.MetaChanged));
        }
    }

    /// <summary>
    /// Replaces the map's surface presets (see <see cref="PresetEdits"/>). The session merges quick consecutive ones
    /// that keep the same names into one undo step.
    /// </summary>
    public sealed class SetSurfacePresets : IEditCommand
    {
        private readonly List<SurfacePreset> _before;
        private List<SurfacePreset> _after;

        public SetSurfacePresets(IReadOnlyList<SurfacePreset> before, IReadOnlyList<SurfacePreset> after)
        {
            _before = Copies.Of(before ?? throw new ArgumentNullException(nameof(before)));
            _after = Copies.Of(after ?? throw new ArgumentNullException(nameof(after)));
        }

        /// <summary>Takes over the end presets of <paramref name="next"/> when it ends with the same names in the same order.</summary>
        internal bool TryAbsorb(SetSurfacePresets next)
        {
            if (!_after.Select(p => p.Name).SequenceEqual(next._after.Select(p => p.Name))) return false;
            _after = next._after;
            return true;
        }

        public void Do(MapDocument d, List<EditChange> ch) => Apply(d, _after, ch);
        public void Undo(MapDocument d, List<EditChange> ch) => Apply(d, _before, ch);

        private static void Apply(MapDocument d, List<SurfacePreset> presets, List<EditChange> ch)
        {
            d.Surfaces = Copies.Of(presets);
            ch.Add(new EditChange(EditChangeKind.PresetsChanged));
        }
    }

    /// <summary>Appends offset copies of the pieces. Ignored as a whole if they would not all fit.</summary>
    public sealed class Paste : IEditCommand
    {
        private readonly List<PieceRef> _pieces;
        private List<PieceRef> _added; // as AddPiece._added
        private int _start;

        public Paste(IEnumerable<PieceRef> pieces, Vec3 offset)
        {
            _pieces = (pieces ?? throw new ArgumentNullException(nameof(pieces))).Select(Copies.Of).ToList();
            foreach (var p in _pieces)
            {
                p.Pos[0] += offset.X;
                p.Pos[1] += offset.Y;
                p.Pos[2] += offset.Z;
            }
        }

        public void Do(MapDocument d, List<EditChange> ch)
        {
            if (_pieces.Count == 0 || d.Pieces.Count + _pieces.Count > MapSerializer.MaxPieces) return;
            _start = d.Pieces.Count;
            d.Pieces.AddRange(_added ?? (_added = _pieces.Select(Copies.Of).ToList()));
            ch.Add(new EditChange(EditChangeKind.Added, Range()));
        }

        public void Undo(MapDocument d, List<EditChange> ch)
        {
            d.Pieces.RemoveRange(_start, _pieces.Count);
            ch.Add(new EditChange(EditChangeKind.Removed, Range()));
        }

        private int[] Range() => Enumerable.Range(_start, _pieces.Count).ToArray();
    }

    // Documents hold mutable arrays; history and clipboard must never share them.
    internal static class Copies
    {
        public static float[] Of(float[] a) => (float[])a?.Clone();

        public static PieceRef Of(PieceRef p) => new PieceRef
        {
            Piece = p.Piece,
            Pos = Of(p.Pos),
            Rot = Of(p.Rot),
            Scale = Of(p.Scale),
            Surface = p.Surface,
            EdgeSurface = p.EdgeSurface,
            Text = p.Text,
            Color = p.Color,
        };

        public static List<SurfacePreset> Of(IReadOnlyList<SurfacePreset> presets) => presets.Select(p => p.Clone()).ToList();

        public static Pose Of(Pose p) => p == null ? null : new Pose { Pos = Of(p.Pos), Rot = Of(p.Rot) };

        public static Markers Of(Markers m) => new Markers
        {
            Start = Of(m.Start),
            Finish = Of(m.Finish),
            Podium = Of(m.Podium),
            Checkpoints = m.Checkpoints?.Select(Of).ToList() ?? new List<Pose>(),
        };
    }
}
