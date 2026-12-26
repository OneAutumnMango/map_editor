using System;

namespace MapEditor.Format.Editing
{
    /// <summary>Grid-step taps and the cursor's output snap (pure helpers for the editor's placement cursor).</summary>
    public static class GridStep
    {
        /// <summary>A movement key released before this many seconds is a tap (one grid step); held longer it moves continuously.</summary>
        public const float TapSeconds = 0.2f;

        /// <summary>
        /// One grid step along the world axis among ±X, ±Z nearest to the horizontal part of <paramref name="dir"/>.
        /// Zero when <paramref name="dir"/> has no horizontal part or <paramref name="size"/> is not positive.
        /// </summary>
        public static Vec3 Horizontal(Vec3 dir, float size)
        {
            if (size <= 0f || (Math.Abs(dir.X) < 1e-6f && Math.Abs(dir.Z) < 1e-6f)) return new Vec3(0f, 0f, 0f);
            return Math.Abs(dir.X) >= Math.Abs(dir.Z)
                ? new Vec3(Math.Sign(dir.X) * size, 0f, 0f)
                : new Vec3(0f, 0f, Math.Sign(dir.Z) * size);
        }

        /// <summary>
        /// The cursor's output position: grid-snapped when the grid is on, unless <paramref name="hold"/> (an anchor
        /// fit, a turn holding the grid, or a freshly seeded selection that no input has moved yet, which must show
        /// its document pose exactly).
        /// </summary>
        public static Vec3 Output(Vec3 p, bool gridOn, float size, bool hold) =>
            gridOn && !hold && size > 0f ? Snap.Grid(p, size) : p;
    }

    /// <summary>
    /// One movement key's tap / hold state: <see cref="Update"/> returns true on the press (one grid step);
    /// <see cref="Repeating"/> is true once the key has been held <see cref="GridStep.TapSeconds"/> (continuous movement).
    /// </summary>
    public sealed class KeyTap
    {
        private float _held = -1f;

        public bool Down => _held >= 0f;
        public bool Repeating => _held >= GridStep.TapSeconds;

        /// <summary>Advances by <paramref name="dt"/> seconds; true on the frame the key goes down.</summary>
        public bool Update(bool down, float dt)
        {
            if (!down) { _held = -1f; return false; }
            if (_held < 0f) { _held = 0f; return true; }
            _held += dt;
            return false;
        }
    }
}
