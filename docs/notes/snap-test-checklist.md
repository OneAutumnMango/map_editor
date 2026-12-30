# Snap test checklist

Run in game with `DebugSnapLog = true`.

- Straight, curve (R20, R30), S-bend, slope, banked curve, bank transition, junction, tunnel bend, standalone border: the near end, facing the held piece, is reachable with G + X. A curve's far end is out of reach: to use the held curve's other end, turn it with R first (before holding G).
- Curve to curve and wall to wall join flush; a mirrored (H/J/K) and a stretched piece too.
- A joint needing 90°: nothing until X; releasing G without X moves nothing.
- Ctrl+Z while holding G: one undo, no snap; preview follows the change.
- X while holding G does not restart the replay; X alone does.
- LT still snaps.
- G + V: a slightly turned piece moves to the joint and keeps its rotation; releasing V first, then G, keeps the unturned pose. Ctrl+V still pastes.
- Hold G beside large curves and move: frame rate holds. Note any hitch on the first G near a new piece type.
