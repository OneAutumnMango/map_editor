# MapMaker: Signs & Decor assets

## Scope

New placeable assets in a "Signs & Decor" palette family. Utilities (saved groups, autosave, measure tool) get their own spec.

| Id | Item | Solid |
|---|---|---|
| `asset/flat-arrow-{straight,left,right,uturn}` | Arrow lying flat, 0.2 m thick, placed like any other item | no |
| `asset/flat-text` | Flat text | no |
| `asset/sign-arrow` | Standing arrow sign (board on posts) | yes |
| `asset/sign-text` | Blank sign: the colour is the board, typed text shows on it in dark writing | yes |
| `asset/float-{arrow,text}` | Floating arrow or text, no posts | no |
| `asset/cone`, `asset/block` | Cone, coloured block | yes |
| `asset/light-strip` | Unlit-bright upright strip, 0.15 x 4 x 0.15 m | no |

Non-goals: custom images or models, animation, movable cones, a font choice, draping after the road changes outside a map rebuild or edit.

## Architecture

Meshes are generated at runtime; text uses TextMeshPro with a font the game already ships. Materials are new instances of the URP Unlit shader, which the game ships (see docs/notes/signs-spike.md). No asset bundles.

- `MapMaker.Format/Catalog/AssetIds.cs`: the ids, and for each id its traits (solid, has text, drapes, default colour). No Unity dependency.
- `MapMaker/Catalog/AssetCatalog.cs`: one `PieceTemplate` per id, registered next to the harvested pieces and obstacles, so palette, placement, selection, scale and thumbnails work unchanged. `PieceInfo.Family` is "Signs & Decor".
- `MapMaker/Building/AssetMeshes.cs`: builds the meshes. `MapMaker/Building/AssetStyle.cs` applies one instance's text and colour in both `MapBuilder` and the editor's `LiveScene`.
- `MapMaker/Building/Drape.cs`: for flat text (arrows keep their shape), raycasts each vertex along the piece's local down axis onto track colliders and lifts it slightly along the hit normal. A vertex with no hit within 2 m stays where it was. Text is subdivided finely enough to follow curves.

## Data

`PieceRef` gains two optional fields:

- `text`: at most 64 characters, single line; ignored by items without text. Rich-text tags are disabled so typed `<` shows literally.
- `color`: `#RRGGBB`; missing means the item's default.

Every place that copies a `PieceRef` (copy/paste, duplicate, repeat placement, undo) must carry both.

A map containing any `asset/` piece is written as `formatVersion` 4. `SupportedFormatVersion` becomes 4, so older builds refuse these maps with the existing "Update the map maker" message. Maps without assets keep their current version.

`LayoutHash` skips non-solid asset pieces and includes solid ones by id, position, rotation and scale. Text and colour are never hashed: sign boards have a fixed size, so they cannot change collision. Existing maps keep their hashes.

## Editor behaviour

- The inspector shows a Text field (for items with text) and a colour picker for asset pieces. Typing must not trigger editor hotkeys. Each committed edit is one undo step and applies to all selected asset pieces that support it.
- Mirror swaps `flat-arrow-left` and `flat-arrow-right` orientation by mirroring arrow geometry; text is always drawn readable.
- Flat text re-drapes after being moved, and once the map build has placed all road pieces.

## Collision

Solid items get static colliders with no rigidbody, on layer 16 (RoadCombined) only: cars collide with that layer alone, and a collider on a floor layer (0, 1, 2, 8, 9) would be driven on as road. Each is a child of its part with the same mesh and no renderer. Non-solid items get no collider. Every item must stay clickable in the editor, which picks assets by their mesh bounds.

## Errors

- Unknown `asset/` id: skipped with a log line, like any unknown piece.
- Invalid `color`: default colour, one warning.
- Over-long `text`: rejected by `MapValidator`.
- Font or material not found: log an error and leave the text or item out; the rest of the map builds.

## Testing

1. **Spike first, in game:** one flat arrow and one line of text, to prove material, font and collider-free picking work. Stop and revisit the design if they don't.
2. Unit tests in `MapMaker.Format.Tests`: asset id traits, serialisation round trip, version 4 only when assets are present, validator limits, layout hash (non-solid ignored, solid counted, old maps unchanged).
3. In-game checklist: each item places, saves, reloads, races; draping on flat, banked, looped and wall pieces; solid collision; mirror; copy/paste/undo keep text and colour; online host and client see the same result.

## Rollout

Release as the next minor version. Update the README (new family, fields, "everyone online needs the update").
