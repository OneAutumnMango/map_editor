# Snap test checklist

Run in game with `DebugSnapLog = true`.

- Straight, curve (R20, R30), S-bend, slope, banked curve, bank transition, junction, tunnel bend, standalone border: every road end is reachable with G + X.
- Curve to curve and wall to wall join flush; a mirrored (H/J/K) and a stretched piece too.
- A joint needing 90°: nothing until X; releasing G without X moves nothing.
- Ctrl+Z while holding G: one undo, no snap; preview follows the change.
- X while holding G does not restart the replay; X alone does.
- LT still snaps.
- Hold G beside large curves and move: frame rate holds. Note any hitch on the first G near a new piece type.
