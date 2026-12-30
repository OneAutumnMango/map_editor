# Surface presets and magnet surface

**Status:** design agreed in chat on 2026-12-29; awaiting review of this text.

## Goal

Let a map author define their own surfaces, and ship one built-in "Magnet" preset that shows what is possible and that the author tunes by driving on it.

## Scope

- A preset editor in the map editor: create, duplicate, edit, delete.
- Presets stored in the map file.
- Magnet as a preset property, tunable during test drive.

Not included: a preset library shared across maps, magnet as a separate mod, custom textures or sounds.

## Preset data

`MapDocument.Surfaces`: a list of

| Field | Meaning |
|---|---|
| `name` | unique in the map; must not match a game surface name; `PieceRef.Surface` refers to it |
| `base` | game surface that supplies look, sounds, car modifiers and unchanged values |
| `tint` | colour applied to the copied material |
| `acceleration`, `friction`, `grip`, `driftFriction` | map to `accelerationModifier`, `friction`, `stickyness`, `driftFriction`; omitted = the base value. `bounce` was removed: it had no effect in game |
| `magnet` | pull strength, 0 = off, 1 = as strong as normal gravity |
| `magnetGrab` | how far from a surface the pull still holds, in metres |
| `magnetRelease` | how long the pull lasts after losing contact, in seconds |

At most 32 presets per map. Numbers must be finite and are clamped to fixed ranges; the ranges are set in the implementation plan.

## Behaviour

**Runtime copies.** When a map is loaded or edited, each preset becomes a copy of its base `Surface`, appended to `SurfaceManager.instance.surfaces` in list order and removed on leaving the map. Online clients build from the same bytes, so list indexes match.

**Editing.** Changing a value updates the existing copy in place, so it applies at once. Preset changes go through the editor's undo history. Deleting a preset that pieces use asks first and returns those pieces to their base surface. Renaming updates the pieces that use it.

**Magnet.** While the car touches a magnet surface, normal gravity on the car is replaced with a pull along the reverse of the floor normal. It ends after a jump, or `magnetRelease` seconds after contact is lost.

**Built-in Magnet.** Asphalt base, magnet 1, distinct tint. It appears in the surface list of every map and is copied into the map on first use. The copy is editable and has "reset to default". Starting values for grab and release come from the prototype; the author's tuned values become the shipped default later.

**Tuning while driving.** The preset panel can be opened during a test drive and changes apply immediately. It is locked during a validation run.

## Records and compatibility

- The layout hash includes the physics values of presets that pieces use. Name and tint are excluded.
- A map without presets keeps its current hash, format version 1 and records.
- A map with presets is written as format version 2, so older builds refuse it with "update the map maker".
- Everyone online needs the updated mod.

## Errors

- Unknown `base`, duplicate name or too many presets: the map is rejected with the JSON path.
- A tint that the material does not support: the preset still works, and a warning is logged once.

## Testing

- Unit tests: serialisation round trip, version selection, validation, hash stability for existing maps, hash changes for physics values only, undo and rename.
- In game, by the author: each slider has an effect, magnet on a wall, loop and ceiling, seams between pieces, jumping off, online with a second player.

## Build order

1. Preset format, validation and hash, with tests.
2. Loading copies into the game, including magnet physics.
3. Preset panel and built-in Magnet, usable in test drive.
4. Tuning by the author, then update the shipped defaults.

## Risks

- **Loops and wall transitions.** The game's floor check tries straight down first and reaches 1 m, so the car may jitter or detach. Camera and steering upside down are untested. Because magnet is now built with the editor rather than prototyped first, a failure here is found later; presets still ship without it.
- **Round modifiers** that the game adds to a base surface do not apply to presets built on it.

## Magma (added 2026-12-29)

A surface preset has a **Magma** tick (`SurfacePreset.Magma`): its copy takes the game Magma surface's car modifiers, so the kill timer and countdown are the game's. Driving between magma surfaces keeps one countdown running (`MagmaCarryOverPatch`). The tick counts in the layout hash. **Magma time** (`MagmaTime`, 0.5-30 s, omitted = the game's) sets how long a car lasts; moving between magma surfaces with different times keeps the lesser of the time left and the new surface's time. Tint is the preset's own.

To test in game: the countdown appears and kills; leaving cancels it; magma to a magma preset and back keeps counting; death in a test drive behaves.

Surface editor edits are a draft until **Save** (one undo step); New, Duplicate and Delete act at once. Death and the finish drop the car back to the default surface so magma applies again.

A surface based on Magma is not tinted: its material has no colour property, so it keeps the lava look.
