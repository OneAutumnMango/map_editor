# Map Editor — Sub-project 2: In-game editor (design)

**Status:** design by the controller from the user's stated requirements (2026-12-24 brainstorm, plus "the menu should use/be like the game's trap-placement menu"). Technical basis: `docs/notes/editor-spike.md`.
**Version:** 0.2.0. Builds on Core (`2026-12-24-core-design.md`) and on online sync.

## Goal

Build and edit a map inside the game, using the same controls and feel as the game's party-mode trap placement. Save it to the maps folder and test drive it straight away.

## Scope

**In:**
- **Entering and leaving the editor:** toggle editor mode while hosting a solo or local race (time trial recommended) on any stock level. That level is the host.
- **Placement controller copied from the game's `Obstacle`:**
  - Camera-relative WASD movement; E and Q move up and down.
  - F cycles speed through Slow 1, Standard 8 and Fast 30 m/s.
  - Shift snaps to the surface; Ctrl snaps to anchors (bounds-edge connection points on neighbouring pieces).
  - R gives a 90° quarter turn. Numpad 7 and 9 yaw; numpad 1 and 3 tilt.
  - Hold RMB, Alt or RT to rotate.
  - Hold Enter for 0.5 s to place, with a fill indicator. The camera orbit and zoom come from the game's obstacle camera rig.
  - Input is read from the player's own `ObstaclePlacement` action map, so the user's rebinds and gamepad still work.
- **Editor additions to the game's controls:**
  - **Grid snap:** G toggles it; [ and ] change the grid size (1, 2.5, 5, 10 m; default 5). It snaps position on X, Z and height.
  - **Angle snap:** 15°, 45° or 90° steps for yaw and tilt while snapping is on.
  - **Mouse:** click a piece to select it; the cursor stays visible. Camera orbit happens only while MMB is held, because LMB picks.
  - **Selected piece:** move it with the same controls; Delete removes it.
  - **Edit commands:** Ctrl+Z / Ctrl+Y for undo/redo (at least 200 steps), Ctrl+C / Ctrl+V for copy/paste (paste goes at the cursor), Ctrl+D to duplicate.
- **Palette (UI):**
  - A uGUI panel built from code, styled after the game's obstacle cards. Where available it reuses the card prefab, font, key icons and ghost materials, with a plain uGUI fallback if any of those are missing.
  - It shows the catalog tree (Family → shape → variant → track) with a search box. Each piece card has a name and, where possible, a thumbnail rendered from the prototype. Choosing a card makes it the piece being placed.
- **Inspector:** for the selected piece, show the id, position, rotation and scale, with editable numbers, plus a surface dropdown (the game's surfaces) and a delete button.
- **Markers:** place the Start marker (spawns follow it) and the Finish marker with the same controls. A map-level death-depth field.
- **Map panel:** name, id (auto-generated from the name), author, version. Buttons for New (empty map on this host), Load (maps for this host), Save (Ctrl+S, to the user maps folder) and Save as.
  - Unsaved changes are flagged, and leaving the editor with unsaved changes asks first.
  - Saving writes the same `.ssmap.json` format that Core reads, and validates before writing.
- **Test drive:**
  - F5 drives from the current cursor position and heading, or from Start.
  - It saves to a working copy, rebuilds the map in place (`PendingMap` plus `LevelManager.InitLevel`, per spike §6), resets checkpoints, and teleports and revives the car.
  - Leaving the test drive with the editor key returns to the editor where you left it.
  - While driving, a live trail line of the car's path is drawn and stays visible back in the editor until cleared.
- **Hints row:** the current controls with the game's key icons (`InputDeviceManager.GetIcon`), toggled with T, as in the game.
- **Safety:**
  - The editor refuses to open in online sessions and during the party placement phase.
  - On entry it saves and switches the action map, makes the car kinematic and takes over the camera and cursor.
  - On exit it restores everything, even if something fails partway. While active it re-asserts its state each frame, because the game keeps re-hiding the cursor and forcing the Player map back.

**Out:**
- Multi-select and box select.
- Custom geometry.
- Checkpoints (stock levels have none to clone).
- Editing while online.
- Party placement of traps on custom maps.
- Publishing (sub-project 5).
- A recap-style looping ghost.

## Architecture

- **`MapEditor.Format/Editing` (pure, unit-tested):**
  - `EditSession` holds the `MapDocument`, selection, clipboard and dirty flag.
  - `ICommand` with Add, Remove, Move/Transform, SetSurface, SetMarker and SetMeta commands; `UndoStack`.
  - `Snap` helpers for grid, angle and anchors given bounds.
  - `IdFromName`.
- **`MapEditor/Editor` (Unity):**
  - `EditorController` is the mode state machine: Off, Editing, TestDrive.
  - `EditorInput` reads the action map and the editor keys through the Input System.
  - `EditorCamera` drives the obstacle vcam rig.
  - `PlacementCursor` holds the ghost and the movement, speed, snap and rotate logic.
  - `LiveScene` maps document pieces to live objects named `"{index}:{pieceId}"`. It reuses the built map root when entering, and instantiates prototypes for new pieces without tile registration until the next rebuild.
  - `Picker` raycasts against layer 0.
  - `TestDrive` handles the rebuild in place, teleport and trail.
- **`MapEditor/Editor/UI`:** `EditorCanvas`, `PalettePanel`, `InspectorPanel`, `MapPanel`, `HintsRow` and `Toast`. The missing-piece toast deferred from Core lands here too.
- The spike prototype (`src/MapEditor/Spike`) is deleted once the editor replaces it.

## Keys

The editor toggle is **F7**; it is configurable as `Editor.ToggleKey`. Test drive is **F5**. Everything else follows the `ObstaclePlacement` bindings plus the additions above. The hints row always shows the effective bindings.

## Error handling

- No catalog yet, or not the host: a toast, and the editor stays closed.
- A save fails validation: a toast lists the issues, and nothing is written.
- A rebuild fails: the existing Core failure path restores stock; a toast tells the user they are back in the editor with the document intact.
- An exception in an editor frame is logged once, and the editor exits safely, restoring input, camera and cursor.

## Testing

- The `Editing` logic gets xUnit tests: every command's do/undo, undo-stack limits, snapping maths and id generation.
- The Unity side is checked by a manual test list run by the user in one session. Agents must not launch the game unless the controller says the user is away.
