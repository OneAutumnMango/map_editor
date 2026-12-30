# G snap: joint faces and a cycle key

## Problem

G snap considers every planar face. Curves and banks have 50-118 faces (BepInEx logs), mostly facets of curved
surfaces. The user reports:

- lag with big pieces (suspected cause: face pairs recomputed every frame; not profiled);
- joins to the wrong face or piece;
- unwanted rotation.

Main uses: road to road (curves included), and borders/walls.

## Design

### 1. Joint faces

A face is a joint face when both hold, in the piece's pose frame:

- its normal is within 5° of +/-X, +/-Y or +/-Z;
- its plane is within 0.05 m of the piece's bounds on that side (bounds taken from all its faces' surface points).

This keeps the ends of straights, curves and slopes, the outer sides of walls and borders, and flat tops and
bottoms that reach the bounds. It drops curved-surface facets (a small facet tangent to the bounds may survive).

Faces under 1% of the largest face are ignored, except those that meet both conditions, so long roads and large curves
keep their end caps. Faces under 0.02 m² are always ignored.

A piece with no joint face falls back to its 8 largest faces.

The filter is a pure function in `FaceSnap`, applied to both the moving piece and the targets. `FaceProbe` caches the
filtered list. It works on the output of all three sources (mesh, rays, box).

### 2. Ranking

Reach, `FrontMargin` and lowest-corner anchoring are unchanged. For G snap, `SnapRange` limits the gap between the
joined ends (the distance between their lowest corners), not how far the piece's pivot moves: turning a large curve
swings its pivot far even when the ends nearly touch. Surface snap uses `SnapRange` as before.

- Each pair that survives them scores `distance + 2 m * (turn / 45°)`. Lowest score wins. So a joint needing less turn
  is preferred, but a far one does not beat a near one for a few degrees.
- The automatic choice only takes pairs turning 45° or less.
- `TieDistance` is replaced by the score.

### 3. Cycle key

- `FaceSnap` returns a ranked list instead of one fit: the automatic choices by score, then the pairs turning
  45-100° by score. Poses within 0.01 m and 1° of an earlier entry are dropped. At most 16 entries. Entries whose
  gap is over `SnapRange` are dropped.
- While G is held, **X** steps to the next entry and wraps. The face preview follows. Releasing G keeps the shown
  pose, as today.
- With no automatic choice but some 45-100° entries, nothing is shown until X is pressed.
- The index resets when G is released or the list is rebuilt.
- The hints row gains `X Next joint`.
- Gamepad: LT snaps as today with the new ranking. No cycling.
- X already restarts the test drive replay (`ResetGhosts`, gamepad R3). While G is held on the keyboard that action is
  ignored, so X only cycles.

### 4. Lag

The list is rebuilt only when the held pose, piece, scale or document changes, or G is pressed. Otherwise the
current entry is reused each frame. The filter cuts the pair count, so moving with G held is cheap too.

### 5. Snap without turning

Holding **V** with G moves the piece without rotating it: position is the target face's lowest corner minus the moving
face's lowest corner under the current rotation. Only pairs whose would-be turn is 45° or less are listed, all
automatic; the would-be turn still counts in the score, so better-aligned faces win. Once V is used, the mode lasts
until G is released, so releasing V first doesn't commit a turned pose. Ctrl+V is unaffected. Keyboard only.

### Errors and logging

No new failure paths. The existing `[Editor] anchor snap` lines stay; `DebugSnapLog` also prints the joint-face count
and the chosen entry's index.

## Testing

- Unit tests (`FaceSnapTests.cs`): filter keeps box faces and end caps and drops inner and angled faces; fallback;
  score ordering; 45° automatic cap; 100° cycle cap; dedupe. Update expectations that assume the old ranking.
- In game: with `DebugSnapLog`, check that curves, slopes, banks, junctions and walls keep their end faces. Join
  curve to curve and wall to wall, cycle with X, and hold G beside large pieces while watching frame rate.

## Risks

- A road end not square to the piece's axes (possible on some banks or junctions) would not be a snap target. The
  in-game shape check must cover this; if found, widen the filter for that case.
- The first probe of a piece type costs about 12,000 ray casts. Time it; optimise only if noticeable.

## Non-goals

Mouse aiming, typed or hand-authored snap points, choosing centre or other corners, snapping to sloped faces,
gamepad cycling, grid/angle/surface snap changes.
