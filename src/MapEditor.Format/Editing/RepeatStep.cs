using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>Ctrl+R: the move from one copy to the next, applied once more.</summary>
    public static class RepeatStep
    {
        /// <summary>last · (previous⁻¹ · last): the step is taken in the last copy's own frame, so curves chain.</summary>
        public static Pose Next(Pose previous, Pose last)
        {
            Vec3 p0 = Pos(previous), p1 = Pos(last);
            Quat q0 = Rot(previous), q1 = Rot(last);
            var local = q0.Inverse();
            var pos = p1 + q1 * (local * (p1 - p0));
            var rot = q1 * (local * q1);
            // Normalized, so a long chain does not drift.
            float n = (float)System.Math.Sqrt(Quat.Dot(rot, rot));
            if (n <= 0f) { rot = Quat.Identity; n = 1f; }
            return new Pose
            {
                Pos = new[] { pos.X, pos.Y, pos.Z },
                Rot = new[] { rot.X / n, rot.Y / n, rot.Z / n, rot.W / n },
            };
        }

        private static Vec3 Pos(Pose p) => new Vec3(p.Pos[0], p.Pos[1], p.Pos[2]);
        private static Quat Rot(Pose p) => new Quat(p.Rot[0], p.Rot[1], p.Rot[2], p.Rot[3]);
    }

    /// <summary>
    /// The placed and duplicated copies Ctrl+R steps between, held by object identity (indexes shift on delete).
    /// Steps whose copy is no longer in the map (deleted, undone) are passed over.
    /// </summary>
    public sealed class RepeatTrail
    {
        private readonly List<(PieceRef source, PieceRef copy)> _steps = new List<(PieceRef, PieceRef)>();

        /// <param name="source">What <paramref name="copy"/> was duplicated from; null for a placed piece (the copy before it).</param>
        public void Add(PieceRef copy, IReadOnlyList<PieceRef> pieces, PieceRef source = null) =>
            _steps.Add((source ?? Latest(pieces).copy, copy));

        /// <summary>False unless the newest copy still in the map has its source there too, both the same piece.</summary>
        public bool TryStep(IReadOnlyList<PieceRef> pieces, out PieceRef previous, out PieceRef last)
        {
            (previous, last) = Latest(pieces);
            return previous != null && last != null && previous.Piece == last.Piece && Has(pieces, previous);
        }

        private (PieceRef source, PieceRef copy) Latest(IReadOnlyList<PieceRef> pieces)
        {
            for (int i = _steps.Count - 1; i >= 0; i--)
                if (Has(pieces, _steps[i].copy)) return _steps[i];
            return default;
        }

        private static bool Has(IReadOnlyList<PieceRef> pieces, PieceRef p)
        {
            for (int i = pieces.Count - 1; i >= 0; i--)
                if (ReferenceEquals(pieces[i], p)) return true;
            return false;
        }
    }
}
