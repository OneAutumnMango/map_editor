# Map Editor screen, track previews and scenery

Status: approved design (2026-12-26). Follows `2026-12-26-menu-entry-design.md` (branch `menu-entry`, 0.3.0).

## Why

In-game testing of 0.3.0 surfaced these complaints:

- Labels are upper case (`MAP EDITOR`, `NEW MAP`), but the game uses title case.
- The panel lists every map as a row, with MORE... pages. It should offer New Map and Edit Map, and Edit Map should be a scrollable list with a track preview like the real level select.
- The level chooser for a new map is unwanted. Scenery should be chosen in the editor.
- A new map shows the host level's whole track in the editor, but test drive builds the map without it. The editor should show what the map is.
- In the Time Trial and Classic level select, a custom map shows its host level's track preview (Active Test shows Snake's track).

## Scope

1. **Title case.** The labels are `Map Editor`, `New Map`, `Edit Map`, and the game's own Back label.
2. **Panel.** The copied game-mode panel holds exactly two rows: New Map and Edit Map. MORE... paging, the Hosts view and `MenuLists.Page` usage in the menu go. `MenuLists.Page` itself stays, since it is tested and harmless.
3. **Edit Map screen.** It is laid out like the game's level select:
   - a scrollable list of the user's maps on the right (vertical `ScrollRect`, rows copied from the game-mode row template, alphabetical, the selected row kept in view);
   - the selected map's name and `N pieces · scenery <Host>` at the top left;
   - a large rotating 3D track preview in the middle.

   Up/Down, the mouse wheel and the scrollbar scroll the list. Submit opens the map (`EditorLauncher.Launch`). Back and Escape return to the panel. With no maps it shows "No maps yet: choose New Map", and Back still works.
4. **Track previews.** `MapPreview.Build(MapDocument)` returns `Level.LevelPreviewMesh[]`:
   - It merges the pieces' prototype meshes (from `PieceCatalog`) in map space into one mesh per material, each a submesh, with a hidden `MeshRenderer` holding the materials.
   - The result is centred on the origin, because the game rotates it around the origin.
   - It is capped at 200,000 vertices: past the cap it returns null.
   - It is built once per rescan or save for each map, and cached by map id and file write time.
   - `CustomLevels` sets each custom `Level.previewMeshes` from it, so the game's level select shows the map's own track. When the result is null it keeps the host's mesh and image.
5. **Preview camera on the Edit Map screen.** The main menu has no preview renderer. The screen owns one camera that renders the preview mesh into a `RenderTexture` shown in a `RawImage`, the same turn speed as the game (15°/s), fitted so the turning footprint (ground-plane diagonal) sits inside the view with a 10% margin, seen from about the level select's angle on a copy of the game's description panel. The camera renders only the preview mesh, using `Graphics.RenderMesh` with `RenderParams.camera` set to it. It exists only while the screen is open, and is destroyed on close or scene unload.
6. **New Map.** It opens the editor at once on the default scenery, `Snake` (falling back to the first stock level), with an empty document. The start marker sits at the host's time-trial spawn and there is no finish.
7. **Empty build in the editor.** For the editor only, `InitLevelPatch` can build a document with no pieces and missing markers. The host's track and collision are hidden as for any map build, the start marker sits where the document says or at the host spawn, and no finish is applied. As a result:
   - A new map shows just the scenery, both from the menu and from the in-editor **New** button (which today goes back to stock).
   - Test drive still refuses without start and finish, with its existing message.
   - Racing and the level select never see an empty build: maps without a finish fail validation as today.
8. **Scenery in the editor.** The Map panel gets a **Scenery** dropdown listing the stock levels (names as `HostNameFor`).
   - Choosing a level other than the current one relaunches the editor on it. `EditorLauncher.Relaunch(doc, file, dirty, host)` snapshots the edited document with `Host` set to the new level, leaves to the main menu without the unsaved-changes prompt (`ExitToMainMenu(skipConfirm: true)`), then runs `Launch` with that document once the main menu is up.
   - The relaunched session keeps `SessionFile`, so Save writes the same file, and keeps the dirty flag, so changing scenery counts as an unsaved change.
   - Markers carry over in map coordinates unchanged, and pieces likewise.
   - If the relaunch fails, the existing launcher failure toast shows and you are left at the main menu. The document is not saved, so the toast says "your changes were not saved".

## Non-goals

- Loading a map of a different scenery from the in-editor Load menu. It stays filtered by the current scenery.
- Thumbnails (`previewImage`) for custom maps. The 3D mesh covers the preview, and the image stays the host's.
- Moving markers when the scenery changes. The host spawn differs per level, and the user moves the start if needed.
- Online: clients see stock levels only, unchanged.
- Hiding the host's start gate (arch, railing, lights). It stays and follows the start marker in the editor, test drive and races (decided 2026-12-26 after in-game testing).

## Interfaces

- `MapPreview.Build(MapDocument doc) -> Level.LevelPreviewMesh[]` (null: no preview). `MapPreview.Get(MapEntry e)` is the cached version. `MapPreview.Clear()` runs on rescan.
- `EditorLauncher.Launch(MapDocument doc, string file, bool dirty, Level host) -> string` (null: started). `Launch(MapEntry, Level)` stays as a wrapper. A null doc means a new empty map.
- `EditorLauncher.Relaunch(MapDocument doc, string file, bool dirty, Level host) -> string`.
- `EditorController.ExitToMainMenu(bool skipConfirm = false)`.
- `InitLevelPatch.SetEditorMap(MapDocument doc)` now accepts an empty document (zero pieces, no finish) and builds it with the host hidden.
- `EditMapScreen` (new, `Menu/EditMapScreen.cs`): `Open()`, `Close()`, `IsOpen`. `MainMenuEntry` routes Back and Escape to it.

## Failure modes

| Risk | Handling |
|---|---|
| A piece prototype has no mesh or its material is missing | Skip that piece in the preview. A preview with no meshes returns null, so the host preview is kept. |
| A huge map makes the merge slow or heavy | The 200k vertex cap returns null. The work happens at rescan, not on hover. |
| The preview camera draws into the menu | It uses its own camera with `targetTexture`, and `RenderParams.camera` limits drawing to it. Its culling mask is a layer unused by the menu canvas, and it is destroyed on close. |
| A scenery relaunch is interrupted (session stopped, lobby timeout) | The existing launcher `Fail` toast shows, plus "your changes were not saved". The editor override is cleared. |
| An empty build leaves the car falling forever | The car is kinematic (parked) while editing. Test drive needs a start and finish. |
| `previewMeshes` set on a custom Level breaks the game's `LevelSelect` scale maths | The mesh is centred and has non-zero bounds, and a zero-size result returns null. |

## Testing

- Unit (Format tests): marker and host rewrite helper for a scenery change, if extracted (`MapFileRules.WithHost(doc, host)` keeps everything but `Host`).
- In game (checklist update, `docs/notes/menu-entry-checklist.md`):
  - title-case labels; the panel has two rows;
  - Edit Map scrolls with the wheel and keys, and shows a rotating preview per map; an empty state with no maps;
  - New Map opens on empty scenery without the level chooser;
  - changing Scenery keeps the pieces and keeps Save on the same file;
  - Time Trial level select shows each map's own track.
