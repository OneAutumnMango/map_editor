using System;
using System.Collections.Generic;
using System.Linq;

namespace MapEditor.Format.Editing
{
    /// <summary>
    /// Commands and pose maths for edits of several selected pieces at once. One piece gets the plain command
    /// (<see cref="SetPose"/>, <see cref="RemovePiece"/>), so single-piece moves keep merging as before; several
    /// get one <see cref="Batch"/>.
    /// </summary>
    public static class GroupEdits
    {
        /// <summary>
        /// The pose a group member takes when the group turns by <paramref name="turn"/> about
        /// <paramref name="pivot0"/> and the pivot then moves to <paramref name="pivot"/>.
        /// </summary>
        public static (Vec3 pos, Quat rot) Follow(Vec3 pos, Quat rot, Vec3 pivot0, Vec3 pivot, Quat turn)
        {
            var (p, r) = PoseOps.RotateAbout(pos, rot, pivot0, turn);
            return (p + (pivot - pivot0), r);
        }

        /// <summary>Removes every listed piece in one undo step (highest index first). Null when the list is empty.</summary>
        public static IEditCommand RemoveAll(IEnumerable<int> indexes)
        {
            var desc = (indexes ?? throw new ArgumentNullException(nameof(indexes))).Distinct().OrderByDescending(i => i).ToList();
            if (desc.Count == 0) return null;
            if (desc.Count == 1) return new RemovePiece(desc[0]);
            return new Batch(desc.Select(i => (IEditCommand)new RemovePiece(i)).ToList());
        }

        /// <summary>Moves the listed pieces: a <see cref="SetPose"/> for one, a <see cref="Batch"/> of them for several.</summary>
        public static IEditCommand SetPoses(IReadOnlyList<int> indexes, IReadOnlyList<Pose> before, IReadOnlyList<Pose> after)
        {
            if (indexes == null) throw new ArgumentNullException(nameof(indexes));
            if (before == null || after == null || before.Count != indexes.Count || after.Count != indexes.Count)
                throw new ArgumentException("one before and one after pose per index");
            if (indexes.Count == 0) return null;
            if (indexes.Count == 1) return new SetPose(indexes[0], before[0], after[0]);
            var cmds = new List<IEditCommand>(indexes.Count);
            for (int k = 0; k < indexes.Count; k++) cmds.Add(new SetPose(indexes[k], before[k], after[k]));
            return new Batch(cmds);
        }

        /// <summary>
        /// Sets the surface of every listed piece whose surface differs, as one <see cref="Batch"/>. Null when none
        /// changes. Null and empty both mean the piece's default surface.
        /// </summary>
        public static IEditCommand SetSurfaces(MapDocument d, IEnumerable<int> indexes, string surface)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            var cmds = new List<IEditCommand>();
            foreach (int i in (indexes ?? throw new ArgumentNullException(nameof(indexes))).Distinct().OrderBy(i => i))
            {
                if (i < 0 || i >= d.Pieces.Count) continue;
                var before = d.Pieces[i].Surface;
                if (string.Equals(before ?? "", surface ?? "", StringComparison.Ordinal)) continue;
                cmds.Add(new SetSurface(i, before, surface));
            }
            return cmds.Count == 0 ? null : new Batch(cmds);
        }
    }
}
