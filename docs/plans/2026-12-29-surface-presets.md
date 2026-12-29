# Surface Presets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Map authors define their own surfaces in the editor, including a tunable magnet, with a built-in Magnet preset.

**Architecture:** Presets live in `MapDocument`; pure rules (format, hash, edits, magnet state) are in `MapMaker.Format` with xUnit tests. `MapMaker` turns each preset into a runtime copy of a game `Surface` and applies magnet pull with Harmony patches; it is verified by building and in game.

**Tech Stack:** C# (netstandard2.1), Unity + BepInEx + Harmony, TextMeshPro, Newtonsoft.Json, xUnit (net9.0).

**Spec:** `docs/specs/2026-12-29-surface-presets-design.md`

**Assumptions:**
- Online clients build from the host's map bytes; surface list indexes differ (and swaps go wrong) if another mod adds surfaces in a different order per machine.
- The car's gravity comes only from `GravityShapeRigidbody.ApplyGravity`; another force pulling the car down would not be replaced.
- The road materials have a `_Color` or `_BaseColor` property; if not, presets work without a tint.

## Global Constraints

- All paths are relative to `map_editor/` (its own git repo). Branch `surface-presets` off `main`. Do not change the version number or changelog.
- Tests: `dotnet test tests/MapMaker.Format.Tests` must pass.
- Build: `dotnet build -c Release src/MapMaker` ends with `0 Error(s)`; `dotnet build -c Release src/MapMaker -p:GameManaged=$PWD/lib/game` also succeeds (add stubs in `lib/game` if a new game type needs them).
- `MapMaker.Format` has no Unity references.
- At most 32 presets per map. Ranges: acceleration 0..5, friction 0..1, grip 0..3, driftFriction 0..5, bounce 0..1, magnet 0..3, magnetGrab 0.5..5, magnetRelease 0..1.
- Built-in preset: name `Magnet`, base `Asphalt`, tint `#B040FF`, magnet 1, magnetGrab 1.5, magnetRelease 0.25, other values omitted.
- Maps without presets keep format version 1 and their current layout hash.

## Review Focus

- Leaving a preset map for the menu or an official level: the game's surface list is back to stock (Task 4).
- Undo after deleting or renaming a preset in use: pieces get their surface back (Task 2).
- A preset named like a game surface (`Ice`, `IceSurface`): refused in the editor, skipped with a warning at load (Tasks 4, 6).
- Restart or respawn while stuck to a wall: the pull does not follow the car to the new spot (Task 5).
- A hand-edited file with friction 5: clamped, so the game's `pow(1 - friction)` never yields NaN (Task 1).

---

### Task 1: Preset data, format version, validation, hash

**Files:**
- Create: `src/MapMaker.Format/SurfacePreset.cs`
- Modify: `src/MapMaker.Format/MapDocument.cs`, `MapSerializer.cs`, `MapValidator.cs`, `Records/LayoutHash.cs`
- Test: `tests/MapMaker.Format.Tests/SurfacePresetTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces:
  - `SurfacePreset { string Name, Base, Tint; float? Acceleration, Friction, Grip, DriftFriction, Bounce; float Magnet = 0, MagnetGrab = 1.5f, MagnetRelease = 0.25f; SurfacePreset Clone(); static SurfacePreset BuiltInMagnet(); }`
  - `SurfacePreset.MaxPerMap = 32`, `SurfacePreset.MaxNameLength = 32`
  - `MapDocument.Surfaces : List<SurfacePreset>` (never null after load)
  - `SurfacePreset MapDocument.FindSurface(string name)` (ordinal ignore case, null if none)

**Security flag:** `security` (map files are untrusted and sent between players)

**Does NOT cover:** whether `Base` or `Name` exist among game surfaces (Task 4; this library has no game list).

- [x] **Step 1: Write failing tests** (`m` = a valid `MapDocument` from the existing test helpers):

```csharp
Round_trip_keeps_every_field            // omitted Friction stays null and is absent from the JSON
Map_without_presets_saves_version_1_and_no_surfaces_key
Map_with_presets_saves_version_2        // and Load accepts it
Version_3_is_refused
Out_of_range_values_are_clamped         // friction 5 -> 1, magnet -1 -> 0, magnetGrab 0 -> 0.5
Non_finite_value_throws_with_path       // JsonPath "surfaces[0].magnet"
More_than_32_presets_is_an_error
Duplicate_name_ignoring_case_is_an_error
Empty_name_long_name_control_char_bad_tint_or_missing_base_is_an_error
Hash_of_map_without_presets_is_unchanged     // assert the literal hash produced by the code BEFORE this change
Hash_changes_with_a_used_presets_physics_value
Hash_ignores_name_tint_and_unused_presets    // rename preset and the pieces' Surface together
```

For the literal in `Hash_of_map_without_presets_is_unchanged`, run that test against untouched `LayoutHash` first and paste the value.

- [x] **Step 2:** Run `dotnet test tests/MapMaker.Format.Tests --filter SurfacePreset`. Expected: FAIL (type `SurfacePreset` missing).

- [x] **Step 3: Implement.** `MapSerializer`: `SupportedFormatVersion = 2`; `Save` writes version 2 when `Surfaces.Count > 0`, else 1, without mutating anything but `doc.FormatVersion`; add `MapDocument.ShouldSerializeSurfaces()`; `Normalize` fills a null list and clamps; `Validate` rejects null entries and non-finite values. Name, base, tint (`#RRGGBB`) and count checks go in `MapValidator` with paths `surfaces[i].<field>`. In `LayoutHash`, a piece whose `Surface` names a preset appends `'Q'`, `Base`, then each physics value (an omitted one as an empty string) in place of `Text(s, p.Surface)`.

- [x] **Step 4:** Run `dotnet test tests/MapMaker.Format.Tests`. Expected: PASS.

- [x] **Step 5: Commit** `git add docs src tests && git commit -m "Map format: surface presets"`

### Task 2: Preset edit commands

**Files:**
- Create: `src/MapMaker.Format/Editing/PresetEdits.cs`
- Modify: `src/MapMaker.Format/Editing/Commands.cs`, `EditSession.cs`, `Selection.cs` (only if its change handling needs the new kind)
- Test: `tests/MapMaker.Format.Tests/Editing/PresetEditsTests.cs`

**Interfaces:**
- Consumes: `SurfacePreset` (`Clone()`, `BuiltInMagnet()`, `MaxPerMap`), `MapDocument.Surfaces`, `MapDocument.FindSurface(string)`
- Produces:
  - `EditChangeKind.PresetsChanged`
  - `SetSurfacePresets(IReadOnlyList<SurfacePreset> before, IReadOnlyList<SurfacePreset> after) : IEditCommand`
  - static `PresetEdits`, each returning `IEditCommand` or null when nothing would change or it is refused:
    `Add(MapDocument d, SurfacePreset p)`, `Change(MapDocument d, string name, SurfacePreset after)` (same name), `Rename(MapDocument d, string name, string newName)`, `Delete(MapDocument d, string name)`, `Assign(MapDocument d, IEnumerable<int> pieces, string name)` (adds the built-in Magnet first when `name` is `Magnet` and the map has none)
  - `string PresetEdits.FreeName(MapDocument d, string wanted)` → `wanted`, `wanted 2`, `wanted 3`, ...

**Security flag:** `none`

**Does NOT cover:** name clashes with game surfaces (the editor panel checks those).

- [x] **Step 1: Write failing tests**

```csharp
Add_then_undo_leaves_no_preset
Add_refuses_a_duplicate_name_and_a_33rd_preset
Rename_moves_the_pieces_and_undo_restores_both
Delete_returns_pieces_to_their_base_surface   // piece.Surface == preset.Base; undo restores
Assign_Magnet_adds_the_built_in_once_as_one_undo_step
Changes_in_one_gesture_undo_as_one_step
History_does_not_share_preset_objects         // mutate the passed object after Execute, then redo
FreeName_numbers_from_2
```

- [x] **Step 2:** `dotnet test tests/MapMaker.Format.Tests --filter PresetEdits` → FAIL.
- [x] **Step 3: Implement.** `SetSurfacePresets` stores clones and reports `PresetsChanged`. Rename and Delete are a `Batch` of it plus `SetSurface`. `EditSession.TryMerge` merges two `SetSurfacePresets` with the same name sequence (absorb `after`).
- [x] **Step 4:** `dotnet test tests/MapMaker.Format.Tests` → PASS.
- [x] **Step 5: Commit** `git commit -am "Editor commands for surface presets"` (after `git add` of the new files)

### Task 3: Magnet state

**Files:**
- Create: `src/MapMaker.Format/MagnetState.cs`
- Test: `tests/MapMaker.Format.Tests/MagnetStateTests.cs`

**Interfaces:**
- Consumes: `SurfacePreset.Magnet`, `.MagnetRelease`; `MapMaker.Format.Editing.Vec3`
- Produces: `MagnetState { bool Active; Vec3 Normal; float Strength; void Step(Vec3? contactNormal, SurfacePreset contact, float dt); void Jumped(); void Reset(); }` and `const float JumpBlock = 0.25f`. `contactNormal` null = touching nothing; `contact` null = touching a non-preset surface.

**Security flag:** `none`

**Does NOT cover:** finding the contact (Task 5).

- [x] **Step 1: Write failing tests**

```csharp
Touching_a_magnet_activates_with_its_normal_and_strength
Touching_a_non_magnet_releases_at_once          // null preset, or Magnet == 0
Contact_lost_holds_for_the_release_time_then_lets_go   // release 0.25: active after 0.2 s, not after 0.3 s
Zero_release_lets_go_on_the_first_step_without_contact
Jump_releases_and_ignores_contact_for_0_25_s
Reset_clears_everything_including_the_jump_block
```

- [x] **Step 2:** `dotnet test tests/MapMaker.Format.Tests --filter MagnetState` → FAIL.
- [x] **Step 3: Implement** as above.
- [x] **Step 4:** `dotnet test tests/MapMaker.Format.Tests` → PASS.
- [x] **Step 5: Commit** `git commit -m "Magnet state"` (after `git add`)

### Task 4: Runtime surface copies

**Files:**
- Create: `src/MapMaker/Building/SurfaceRegistry.cs`, `src/MapMaker/Patches/PresetEffectsPatch.cs`
- Modify: `src/MapMaker/Building/MapBuilder.cs`, `src/MapMaker/Editor/LiveScene.cs`

**Interfaces:**
- Consumes: `SurfacePreset`, `MapDocument.Surfaces`, `EditChangeKind.PresetsChanged`
- Produces: `internal static class SurfaceRegistry { void Sync(IReadOnlyList<SurfacePreset> presets); void Clear(); SurfacePreset PresetOf(Surface s); Surface BaseOf(Surface s); bool IsCopy(Surface s); bool IsGameSurfaceName(string name); }`

**Security flag:** `none`

**Does NOT cover:** round modifiers the game adds to a base surface (spec "Risks"); a tint change showing on an already built test drive (it shows on the next one).

- [x] **Step 1: Implement `SurfaceRegistry`.** `Sync`: copies are kept by name, so a value change updates the same object. New: `Instantiate(base)`, set `name` to the preset name, clone `effects` and `effects.material`, apply tint to `_Color` or `_BaseColor` (log once if neither). Write `accelerationModifier`, `friction`, `stickyness`, `driftFriction`, `bouncyness` from the preset, or the base's value when omitted. `SurfaceManager.instance.surfaces` = game surfaces followed by copies in preset order. A name for which `IsGameSurfaceName` is true (matches `name` or `name + "Surface"`) is skipped with a warning. An unknown base throws `InvalidOperationException("surfaces[i].base: unknown surface '<base>'")`. `Clear` removes copies and destroys them; safe when `SurfaceManager` is gone.
- [x] **Step 2: Wire it.** `MapBuilder.Build` calls `Sync(doc.Surfaces)` inside its `try`, before the piece loop; its failure path, `UndoLast` and `Forget` call `Clear`. `LiveScene.Attach` calls `Sync`; `LiveScene.OnChanged` calls it for `PresetsChanged` and then reapplies each piece's surface. `LiveScene.ApplySurface` uses `MapBuilder.FindSurface`.
- [x] **Step 3: `PresetEffectsPatch`.** `CarEffects` looks effects up by surface object. Prefix `CarEffects.SurfaceChange(Surface current, Surface previous)` and `CarEffects.Ground()`: for each copy involved, add `_surfaceEffects[copy] = _surfaceEffects[BaseOf(copy)]` and the same for `_groundedEffects`, when the base has an entry.
- [x] **Step 4:** Run both build commands. Expected: `0 Error(s)`.
- [ ] **Step 5: In game.** Hand-add to a test map `"surfaces":[{"name":"Slippy","base":"Asphalt","tint":"#40C0FF","friction":0.05}]`, set it on a piece, `"formatVersion":2`. Expected: tinted road, long slide, drift sounds and particles; after returning to the menu, level select opens with no errors in `LogOutput.log`.
- [x] **Step 6: Commit** `git commit -m "Load surface presets as copies of game surfaces"` (after `git add`)

### Task 5: Magnet physics

**Files:**
- Create: `src/MapMaker/Patches/MagnetPatch.cs`

**Interfaces:**
- Consumes: `MagnetState`, `SurfaceRegistry.PresetOf(Surface)`
- Produces: nothing

**Security flag:** `none`

**Does NOT cover:** camera behaviour upside down; ghost cars (they replay positions).

- [x] **Step 1: Implement**, one `MagnetState` per `SphereCarController` (`ConditionalWeakTable`):
  - Prefix `SphereCarController.Simulate(float delta)`: find the contact. While active, first ray from `sphereRigidbody.position` along `-Normal`, length `MagnetGrab`; otherwise, or on a miss, rays along `-car.up` then `Vector3.down`, length `floorRaycastDistance`. Use `floorLayerMask` and ignore triggers. Preset = `PresetOf(SurfaceInfo.surface)`. Call `Step`. `Reset` first if the sphere moved more than 5 m since the last tick (restart, respawn).
  - Postfix `Simulate`: while active with a magnet hit, set `FloorNormal` and `CurrentSurface` to that hit (both through `AccessTools.PropertySetter`), so a floor below a wall does not win.
  - Postfix `PerformJump(Vector3, Vector3)`: `Jumped()`.
  - Prefix `GravityShapeRigidbody.ApplyGravity`, `ref Vector3 ____gravity`: if that body is `sphereGravityShapeRigidbody` of an active car, `____gravity = -Normal * Strength * ____gravity.magnitude`.
- [x] **Step 2:** Run both build commands → `0 Error(s)`.
- [ ] **Step 3: In game**, with a hand-written `Magnet` preset on flat road, a wall ride and a loop: the car drives up the wall and stays; jumping leaves it; Restart on the wall returns to Start and falls normally; other roads feel unchanged. Record what jitters.
- [x] **Step 4: Commit** `git commit -m "Magnet surfaces"` (after `git add`)

### Task 6: Preset panel

**Files:**
- Create: `src/MapMaker/Editor/UI/PresetPanel.cs`
- Modify: `src/MapMaker/Editor/UI/EditorCanvas.cs`, `InspectorPanel.cs`, `UiKit.cs`, `HintsRow.cs`, `src/MapMaker/Plugin.cs`

**Interfaces:**
- Consumes: `PresetEdits.Add/Change/Rename/Delete/Assign/FreeName`, `SurfacePreset.BuiltInMagnet()`, `SurfaceRegistry.Sync/IsGameSurfaceName/IsCopy`, `EditSession.Execute/BeginGesture/EndGesture`
- Produces: nothing

**Security flag:** `none`

**Does NOT cover:** presets shared between maps.

- [ ] **Step 1: Surface dropdown.** `InspectorPanel.LoadSurfaces` lists game surfaces (skip `IsCopy`), then the map's presets, then `Magnet` if the map has none; reload on `PresetsChanged` and map change. Choosing a preset executes `PresetEdits.Assign`.
- [ ] **Step 2: `UiKit.Slider(Transform parent, string label, float min, float max, Action<float> onChanged, Action onBegin, Action onEnd)`** returning the Unity `Slider`, styled like the other controls, with the value shown beside it.
- [ ] **Step 3: `PresetPanel`.** Opened by a `Surfaces` button in the inspector and by `Plugin.PresetPanelKey` (config `Editor/PresetPanelKey`, default F6). Contents: preset dropdown; `New`, `Duplicate`, `Delete`; name field; base dropdown (game surfaces); tint as six colour buttons; sliders for the eight values with the ranges in Global Constraints (an omitted value shows the base's and stays omitted until moved); `Reset to default` (only for `Magnet`: restores `BuiltInMagnet()`). Each change executes `PresetEdits.Change` (a slider drag is one gesture) then `SurfaceRegistry.Sync`. `Delete` of a used preset asks for a second click. A name matching a game surface is refused with a toast.
- [ ] **Step 4: Test drive.** The panel stays available (`ShowDriveHints` must not hide it). Opening it shows and unlocks the cursor; closing restores both. It refuses to open while `GhostRecords.Validating`, and Validate closes it. Add `F6 Surfaces` to the hints row.
- [ ] **Step 5:** Run both build commands → `0 Error(s)`; `dotnet test tests/MapMaker.Format.Tests` → PASS.
- [ ] **Step 6: In game.** Place Magnet on a wall, press F5, F6, drag magnet and release time: the car reacts without restarting. Save, reload, values persist. Undo restores them. A preset named `Ice` is refused.
- [ ] **Step 7: Commit** `git commit -m "Surface preset panel"` (after `git add`)

## After the tasks

- **To test in game:** whether `bounce` does anything. Compare bounce 0 and 1 on landings and wall hits. No decompiled code reads `bouncyness`; if it has no effect, remove the slider or implement it.

The author tunes `Magnet`; their values replace the defaults in `SurfacePreset.BuiltInMagnet()` and in Global Constraints. Online check with a second player: preset surfaces and magnet behave the same for both.
