# Signs & Decor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add placeable arrows, text, signs and decor to MapMaker.
**Architecture:** Ids, traits, arrow outlines, data and rules live in `MapMaker.Format` (no Unity, unit tested). `AssetCatalog` adds one prototype per id to the piece catalog, so placement and editing work unchanged. `AssetStyle` applies an instance's text and colour, and `Drape` bends flat items onto the road; both are called by `MapBuilder` and `LiveScene`.
**Tech Stack:** C# (netstandard2.1), BepInEx, Unity runtime meshes, TextMeshPro, Newtonsoft.Json.
**Spec:** `docs/specs/2027-01-01-signs-decor-design.md`
**Assumptions:** Assumes a game material and a TMP font render on runtime meshes; if they don't, Task 1 stops the plan. Assumes road colliders sit under a `LevelTileObject`; flat items will not drape onto scenery or traps.

All paths are relative to `map_editor/`. Unit tests: `dotnet test tests/MapMaker.Format.Tests`. Plugin build (also deploys to the profile): `dotnet build src/MapMaker -c Release`, expected `0 Error(s)`. Follow the existing test and logging style.

## Global Constraints

- Text: at most 64 characters, single line, rich text off.
- Colour: `#RRGGBB`; missing or invalid means the item's default (invalid logs one warning).
- `formatVersion` is 4 only when a map has an `asset/` piece; `SupportedFormatVersion` = 4.
- Text and colour are never in `LayoutHash`; existing maps keep their hashes.
- Palette family name: `Signs & Decor`.
- No asset bundles, no new assembly references (a new one needs `pwsh build/make-stubs.ps1`).
- Solid items: static colliders, no rigidbody, layer 16 only (no collider on layer 0 or another floor layer). Items: no banner or jump/danger/slow signs; `sign-text` is the `Blank sign` (no default text); `light-strip` is upright, 0.15 x 4 x 0.15; 12 items. Materials: URP/Unlit, `_BaseColor`, one per colour. Non-solid items: no collider.

## Review Focus

- Mirrored sign or text: letters stay readable (Task 5).
- Flat item half off a road edge: the unsupported vertices stay level, nothing stretches to the void (Task 6).
- Road moved or deleted under a flat item: it re-drapes or returns to flat (Task 6).
- Typing W, X, Delete or Ctrl+Z in the text field does not move or delete anything (Task 7).
- Place, copy, paste, duplicate, repeat, eyedropper and blueprint all keep text and colour (Tasks 2, 7).

---

### Task 1: In-game spike (gate)

**Files:** Create (throwaway): `src/MapMaker/Building/AssetSpike.cs`; call it from `MapBuilder.Build` after the piece loop.

**Interfaces:** Consumes: nothing. Produces: a note in `docs/notes/signs-spike.md` naming the source material, its colour property, the TMP font and the scenery collider layer.

**Security flag:** none

- [x] **Step 1:** Spawn at the start marker one runtime-mesh quad with a material cloned from a harvested piece, tinted `#FFCC00`, and one 3D `TextMeshPro` reading `TEST <b>` with `richText = false`. Log the material shader, colour property, font name and a scenery prop collider's layer.
- [x] **Step 2:** Build, load any map. Expected: yellow quad and the literal text `TEST <b>` visible, not pink, not black, and depth-tested (hidden behind walls).
- [x] **Step 3:** Write the note, delete the spike, commit the note. If Step 2 fails, stop and report to the user.

### Task 2: Ids, data and format rules

**Files:**
- Create: `src/MapMaker.Format/Catalog/AssetIds.cs`, `tests/MapMaker.Format.Tests/AssetTests.cs`
- Modify: `src/MapMaker.Format/MapDocument.cs`, `MapSerializer.cs`, `MapValidator.cs`, `Records/LayoutHash.cs`, `Editing/Commands.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `PieceRef.Text`, `PieceRef.Color` (`string`, null = none)
  - `static class AssetIds { const string Prefix = "asset/"; bool IsAsset(string id); IReadOnlyList<AssetInfo> All; bool TryGet(string id, out AssetInfo info); }`
  - `class AssetInfo { string Id; string DisplayName; bool Solid; bool HasText; bool Drapes; string DefaultColor; string DefaultText; }`
  - `MapValidator.MaxPieceTextLength = 64`
  - `class SetStyle : IEditCommand` with `SetStyle(IReadOnlyList<int> indexes, Func<PieceRef, string> text, Func<PieceRef, string> color)`: captures each piece's before values on first `Do`; a null func leaves that field alone.

Ids and traits:

| Id (after `asset/`) | Solid | HasText | Drapes | Default colour | Default text |
|---|---|---|---|---|---|
| `flat-arrow-straight`, `-left`, `-right`, `-uturn` | no | no | yes | `#FFCC00` | |
| `flat-text` | no | yes | yes | `#FFFFFF` | `TEXT` |
| `sign-arrow` | yes | no | no | `#FFCC00` | |
| `sign-text` (`Blank sign`) | yes | yes | no | `#FFFFFF` | |
| `float-arrow` | no | no | no | `#FFCC00` | |
| `float-text` | no | yes | no | `#FFFFFF` | `TEXT` |
| `cone` | yes | no | no | `#FF6A00` | |
| `block` | yes | no | no | `#3A7BFF` | |
| `light-strip` | no | no | no | `#40E0FF` | |

- [x] **Step 1: Write failing tests** in `AssetTests.cs`:
  - `RoundTrip_KeepsTextAndColor`
  - `Save_IsVersion4_OnlyWithAssetPieces` (with asset: 4; without: same as before)
  - `Validator_AcceptsAssetPieceId`
  - `Validator_RejectsText_Over64_OrControlChars` (64 passes, 65 and `"a\nb"` are errors)
  - `LayoutHash_IgnoresNonSolidAssets_AndTextAndColor`
  - `LayoutHash_CountsSolidAssets` (moving `asset/cone` changes it)
  - `Copies_KeepTextAndColor` (through copy/paste and `DeepCopy` paths already tested in `Editing/`)
  - `SetStyle_ChangesAll_UndoRestoresEach`
- [x] **Step 2:** Run tests. Expected: FAIL to compile (`AssetIds` missing).
- [x] **Step 3: Implement.** Add `asset/[^/]+` to `PieceRegex`, and both fields to `Copies.Of(PieceRef)`.
- [x] **Step 4:** Run tests. Expected: all PASS, including `SampleMapsTests`.
- [x] **Step 5:** Commit `Signs & Decor: ids, piece text and colour, format 4`.

### Task 3: Arrow outlines and subdivision

**Files:**
- Create: `src/MapMaker.Format/Catalog/ArrowShapes.cs`, `MeshSubdivision.cs` (same folder), `tests/MapMaker.Format.Tests/ArrowShapeTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `static (float[] Xz, int[] Triangles) ArrowShapes.Get(string kind)`; `kind` = `straight|left|right|uturn`; metres, centred, pointing +Z, fits 4 x 6 m, triangles wind clockwise seen from +Y.
  - `static (float[] Xz, int[] Triangles, int[] FromA, int[] FromB, float[] T) MeshSubdivision.Split(float[] xz, int[] triangles, float maxEdge)`; `FromA`/`FromB` index **output** vertices (always earlier ones): copy the input UVs first, then fill each later vertex in index order as `lerp(out[FromA], out[FromB], T)`.

- [x] **Step 1: Write failing tests:** every kind fits the 4 x 6 box with all triangles wound the same way; `Left` is `Right` mirrored in X; `Split` leaves no edge longer than `maxEdge = 0.5f` and preserves total area within 1e-3.
- [x] **Step 2:** Run tests. Expected: FAIL.
- [x] **Step 3:** Implement. Split by repeatedly bisecting the longest edge, sharing midpoints between neighbours.
- [x] **Step 4:** Run tests. Expected: PASS.
- [x] **Step 5:** Commit `Signs & Decor: arrow outlines and subdivision`.

### Task 4: Catalog entries and meshes

**Files:**
- Create: `src/MapMaker/Catalog/AssetCatalog.cs`, `src/MapMaker/Building/AssetMeshes.cs`
- Modify: `src/MapMaker/Catalog/ObstacleCatalog.cs` (call before `into.MarkReady()`), `src/MapMaker.Format/Catalog/ShapeClassifier.cs` (`PieceFamilies`, and its order list), `PieceTree.cs` (`TreeFamily`), `src/MapMaker/Editor/UI/PalettePanel.cs` (use `DisplayName`, as for Traps)

**Interfaces:**
- Consumes: `AssetIds`, `ArrowShapes.Get`, the Task 1 note.
- Produces: `PieceFamilies.SignsDecor = "Signs & Decor"`; `static void AssetCatalog.Add(PieceCatalog into)`; child object names `"Tint"` (takes the item colour) and `"Label"` (holds `TextMeshPro`).

Sizes in metres (w x h x d): flat arrow 4 x 6; flat text area 8 x 2; sign board 4 x 2 on two 2 m posts; floating items use the board content without board or posts; cone 0.8 x 1.2; block 2 x 2 x 2; light strip 0.15 x 4 x 0.15, upright, bottom at y = 0. Text auto-sizes to its area, so board and area sizes never change.

- [x] **Step 1:** Implement prototypes: `PieceInfo` with `Family = SignsDecor`, `Kind = Prop`, identity native rotation and scale 1, `Bounds` from the meshes; `MeshCollider` (convex, so mirrored scale works) only on solid parts. A failing item is logged and skipped. Add a test in `Catalog/` that the palette tree files a `SignsDecor` item under that family; run tests.
- [ ] **Step 2:** Build, open the editor. Expected: a `Signs & Decor` palette family with 12 items and thumbnails; each places, moves, scales and saves.
- [x] **Step 3:** Commit `Signs & Decor: palette items`.

### Task 5: Apply text and colour

**Files:**
- Create: `src/MapMaker/Building/AssetStyle.cs`
- Modify: `src/MapMaker/Building/MapBuilder.cs` (after `go.SetActive(true)`), `src/MapMaker/Editor/LiveScene.cs` (`Spawn` and `ApplyPose`)

**Interfaces:**
- Consumes: `AssetIds.TryGet`, `PieceRef.Text/Color`, children `"Tint"` and `"Label"`.
- Produces: `static void AssetStyle.Apply(GameObject go, PieceRef piece)`: idempotent, no-op for non-assets, calls `ForceMeshUpdate`.

**Does NOT cover:** the held ghost in the editor, which shows default text and colour.

- [x] **Step 1:** Implement. Share one material per colour. When `scale.x * y * z < 0`, set the Label's local X scale to -1 so letters stay readable. Missing font: log an error once and hide the Label.
- [ ] **Step 2:** Build; load a hand-edited map with `"text": "<b>GO", "color": "#00FF00"`, one `"color": "green"` item, and one mirrored `sign-text`. Expected: literal `<b>GO` in green; default colour plus one warning; mirrored text readable; same in the editor and in a race.
- [x] **Step 3:** Commit `Signs & Decor: text and colour`.

### Task 6: Drape flat items

**Removed after testing:** nothing drapes (arrows are 0.2 m thick, all items stay as placed); the draping code was reverted.

**Files:**
- Create: `src/MapMaker/Building/Drape.cs`
- Modify: `MapBuilder.cs` (second pass after the piece loop), `LiveScene.cs` (end of `Attach` and `OnChanged`)

**Interfaces:**
- Consumes: `AssetInfo.Drapes`, `MeshSubdivision.Split`, `AssetStyle.Apply`.
- Produces: `static void Drape.Apply(GameObject go)`: always starts from the stored undraped mesh.

**Also:** `SelectionHighlight` separates its overlay from flat meshes by their zero-thickness axis; a draped mesh has none, so lift the draped overlay too or it flickers.

**Does NOT cover:** scenery, traps and stock level geometry as drape targets; road changes while a piece is still being dragged.

- [x] **Step 1:** Implement. Call `Physics.SyncTransforms()` once before a pass. For each vertex raycast along `-transform.up` from 2 m above, length 4 m, layer 0, taking the nearest hit that has a `LevelTileObject` parent; place it 0.03 m along the hit normal, else leave it. Split arrow meshes and the `Label`'s TMP mesh (interpolating UVs, UV2 and colours) to 0.5 m edges.
- [ ] **Step 2:** Build; place a flat arrow and flat text on flat, banked, looped, wall and road-edge pieces, then move and delete the road under one. Expected: they follow the surface with no clipping or flicker, overhanging parts stay level, and they re-drape after each change.
- [ ] **Step 3:** Check a 200-arrow map: editor edits show no visible hitch. If they do, re-drape only items whose bounds overlap the changed pieces.
- [x] **Step 4:** Commit `Signs & Decor: flat items follow the road`.

### Task 7: Editing text and colour

**Files:**
- Modify: `src/MapMaker/Editor/UI/InspectorPanel.cs`, `src/MapMaker/Editor/PlacementCursor.cs` (`Eyedrop`, `Place`, the repeat placement at `AddPiece(new PieceRef ...)`)

**Interfaces:**
- Consumes: `SetStyle`, `AssetIds`, `UiKit.Input`, `MapValidator.MaxPieceTextLength`.
- Produces: nothing.

**Security flag:** security (user text input)

**Does NOT cover:** styling an item before it is placed (place it, then edit).

- [x] **Step 1:** Add a `Text` input (character limit 64, shown when any selected piece `HasText`) and a `Colour` row (hex input plus 8 swatches: `#FFFFFF #000000 #FFCC00 #FF6A00 #E03030 #3ADB5A #3A7BFF #40E0FF`, shown for any asset). Commit with one `SetStyle` over the captured selection, following the `_editPieces` pattern; add the text field to `AnyFieldFocused`. Carry `_heldText`/`_heldColor` through eyedropper and place (set in `Eyedrop`, reset in the `CurrentPieceId` setter, include in `HeldExtras`, copy in `Place`); repeat was done in Task 2.
- [ ] **Step 2:** Build. Expected: typing hotkey letters changes nothing in the map; one Ctrl+Z undoes a multi-selection edit; all copy paths keep style; bad hex reverts the field.
- [x] **Step 3:** Commit `Signs & Decor: inspector text and colour`.

### Task 8: Docs and full check

**Files:** Modify `thunderstore/README.md`, `thunderstore/CHANGELOG.md`, `thunderstore/manifest.json` (`1.6.0`); Create `docs/notes/signs-test-checklist.md`

- [ ] **Step 1:** README: list the items, `text`/`color` fields, and "everyone online needs 1.6.0". Changelog `## 1.6.0`.
- [ ] **Step 2:** Checklist from the spec's Testing section and Review Focus; run it, including cone/sign/post collision, author time unchanged after moving an arrow, and an online host and client.
- [ ] **Step 3:** `pwsh build/check-version.ps1 1.6.0` and unit tests pass. Commit `Release 1.6.0: signs and decor`. No tag or publish without the user's go-ahead.
