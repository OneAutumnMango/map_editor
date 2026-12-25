# Editor spike (sub-project 2): findings and recommended architecture

Date: 2026-12-25. Method: decompiled `Assembly-CSharp` (`../decompiled/`), `ilspycmd` member listings of the game's
`Managed/*.dll` and of the profile's `unstripped_corlib/UnityEngine.CoreModule.dll`, and compiling the prototype
against the game's own DLLs. **The game was not launched.** Everything that needs a runtime check is in
[Manual test list](#manual-test-list).

Prototype: `src/MapEditor/Spike/EditorSpike.cs`, behind `[Debug] EditorSpike` (default `false`). It is wired in
`Plugin.Awake` and does nothing when the flag is off. In a race, as the local owner player:

| Key | Prototype action |
|---|---|
| F7 | Placement mode: the game's obstacle camera rig and `ObstaclePlacement` action map drive a ghost piece. Also builds a uGUI panel from code (game TMP font, a game obstacle card, a TMP button and input field). |
| F6 | Free camera: Cinemachine brain off, WASD/QE to fly, right mouse to look, Shift to go faster. Player input is deactivated. |
| F5 | (in placement mode) Test-drive probe: leave the editor and teleport the car to the ghost. |
| F4 | Show or hide the local player's last recorded run with the game's own trail (`PlayerRaceRecapDisplay`). |

While a mode is on, the collider under the mouse is logged once a second. At start, and on first entry, the API
presence, EventSystem, camera and **effective (rebound) bindings** of the `ObstaclePlacement` and `Player` maps
are logged.

**How runtime resolves the DLLs.** `doorstop_config.ini` has `dll_search_path_override = unstripped_corlib`, so
`UnityEngine.CoreModule` comes from the profile's unstripped copy. Every other module (IMGUI, Physics, UI, TMP,
InputSystem, Cinemachine) loads from the game's stripped `Managed/` folder. The plugin compiles against exactly those
files. **A successful compile therefore proves the member exists at runtime.**

---

## 1. Keyboard and mouse via the Input System: OK

- Legacy `UnityEngine.Input` (InputLegacyModule) keeps only `anyKey`, `mousePosition`, `mouseScrollDelta`, touches
  and IME. There is no `GetKey`, `GetKeyDown` or `GetMouseButton`. This is why the earlier F8 fix (3c91ee5,
  `Input/Keys.cs`) moved to the Input System.
- `Unity.InputSystem.dll` (not stripped where it matters; members listed with ilspycmd):
  - `Keyboard.current`, `keyboard[Key]`, and per-key properties (`f4Key`…`f7Key`, `wKey`, `leftShiftKey`, …) of
    type `KeyControl : ButtonControl`.
  - `ButtonControl.isPressed`, `wasPressedThisFrame`, `wasReleasedThisFrame`.
  - `Mouse.current`, `leftButton`, `rightButton`, `middleButton`, `backButton`, `forwardButton`, `scroll`
    (DeltaControl), `WarpCursorPosition`.
  - `Pointer.position` (Vector2Control), `delta`.
  - `Gamepad.current`, `leftStick`, `buttonSouth`, `rightTrigger`, ….
  - `PlayerInput`: `actions`, `currentActionMap`, `SwitchCurrentActionMap(string)`, `ActivateInput()`,
    `DeactivateInput()`, `inputIsActive`, `uiInputModule`, `PlayerInput.all`.
  - `InputActionAsset.FindActionMap`; `InputActionMap.Enable/Disable/FindAction/enabled`.
  - `InputAction.started/performed/canceled` events, `ReadValue<T>()`, `WasPressedThisFrame()`, `bindings`.
  - `InputSystem.onEvent`; `InputSystemUIInputModule.AssignDefaultActions()`.
- `Cursor.visible` and `Cursor.lockState` are present (CoreModule).
- The prototype compiles against all of these.

## 2. Keeping the game from reacting to editor input

**The game's input setup.** Each player has a `PlayerInput` (`PlayerData.inputs`). Its asset is `PlayerInputs`; the
full JSON is in the generated `decompiled/PlayerInputs.cs`. It has two control schemes, `Gamepad` and
`Keyboard&Mouse`, and five maps:

| Map | Used for |
|---|---|
| `Player` | driving, camera switch, settings, rewind, ghost spectate |
| `ObstaclePlacement` | moving and rotating an obstacle in party mode |
| `ObstacleHand` | the pointing hand after you have placed |
| `Menus` | UI navigation |
| `Cursor` | the card-selection cursor |

The game moves between them with `PlayerData.inputs.SwitchCurrentActionMap(name)`, which disables every other map.
For example: `PlayerData.BindToObstacle` → `"ObstaclePlacement"`, `ResetInputsToPlayer` → `"Player"`,
`PlayerCursorNetworking.EnableInputs` → `"Cursor"`, `TutorialDefinition` → `"Menus"`.

The car reads its inputs only through callbacks on the `Player` map (`BindToNetworkPlayer`). Settings open through
`OpenSettings` (Escape / Select). That action is in every map, but it only does something where the game has
subscribed `SettingsMenu.OpenMenu`.

**Disable and restore:**
- **Placement-style editor (recommended):**
  1. Remember `inputs.currentActionMap.name`.
  2. `inputs.SwitchCurrentActionMap("ObstaclePlacement")`. The `Player` map is disabled, so its actions fire
     `canceled` and car inputs go to zero.
  3. Subscribe our own handlers to the map's actions.
  4. To restore: unsubscribe, then `ActivateInput()` and `SwitchCurrentActionMap(saved ?? "Player")`.

  Nobody has subscribed `OpenSettings` on that map outside the obstacle phase, so Escape does nothing. The editor
  can bind its own Escape to its own menu. The prototype does exactly this.
- **Free camera / text entry:** `inputs.DeactivateInput()` disables the current map, and `ActivateInput()` restores
  it. Use this while a TMP input field has focus. Otherwise W/A/S/D would also move the piece.
- **Physics:** set `controller.sphereRigidbody.isKinematic = true` and restore it on exit, so the car does not roll.
  Death below `fogPlane − 3.5` is checked on the sphere position, so a parked kinematic car is safe.
- **Things the game re-asserts behind our back:**
  - `RaceCountdown` → `ResetInputsToPlayer()`.
  - Respawn / `BindToNetworkPlayer` → `"Player"`.
  - `InGameMenu.OnEnable` installs an `InputSystem.onEvent` hook. Every 0.1 s it calls `InGameMenu.HideCursor()`
    (`visible = false`, `Confined`) unless the game is in a menu or Settings. **The editor must re-show the cursor
    every frame** (the prototype does this in `LateUpdate`), or Harmony-prefix `InGameMenu.HideCursor` while
    editing.
  - Only edit during `Racing` (or time trial), never during the party `PlacingObstacles` state: that state calls
    `EnableObstaclePlacementView` every frame, which rewrites `ObstacleFollow`.
- **Other local players** (split-screen) keep their own `PlayerInput`. The editor is single-player: use
  `PlayerInput.all` to deactivate the others, or refuse to open with more than one local player.

## 3. UI technology

### IMGUI: not usable for an editor

`UnityEngine.IMGUIModule.dll` is 85 KB and code-stripped. Members found with ilspycmd:

| Type | What is left |
|---|---|
| `GUI` | **only** `Label` (3 overloads), `Box` (2), `color`, `backgroundColor`, `contentColor`, `changed`, `enabled`, `skin` (get/set), `matrix`, the `WindowFunction` delegate type |
| `GUILayout` | **only** `Width(float)` and `Height(float)` |
| `GUIStyle` | full properties (`font`, `fontSize`, `normal`/`hover`/…, `padding`, `alignment`, `richText`), `Draw`, `CalcSize` |
| `GUISkin` | all style slots (`button`, `textField`, `window`, …), `GetStyle`, `FindStyle` |
| `Event` | `current`, `type`, `rawType`, `mousePosition`, `button`, `keyCode`, `Use()` |
| `GUIUtility` | `hotControl`, `keyboardControl`, `GetControlID`, `systemCopyBuffer`, `ExitGUI` |

**Missing:** `GUI.Window`, `GUI.Button`, `GUI.TextField`, `GUI.Toggle`, `GUI.BeginScrollView`, every `GUILayout`
control, `BeginScrollView` and `BeginArea`.

A widget kit could be hand-rolled from `GUIStyle.Draw` + `Event` + `GUIUtility.GetControlID`, but text editing
would have to be written from scratch. **Verdict:** IMGUI is fine for a debug overlay (`GUI.Box`/`Label`, as the
prototype does) and nothing more.

### uGUI + TextMeshPro built from code: feasible

These are present and used by the prototype, which compiles:
- `UnityEngine.UI.dll`: `Canvas`, `CanvasScaler`, `GraphicRaycaster`, `Image`, `RawImage`, `Button`, `ScrollRect`
  (`content`, `viewport`, `verticalNormalizedPosition`, `scrollSensitivity`), `RectMask2D`, `Mask`, `Scrollbar`,
  `Slider`, `Toggle`, `GridLayoutGroup`, `VerticalLayoutGroup`, `LayoutElement`, `ContentSizeFitter`,
  `DefaultControls`.
- `Unity.TextMeshPro.dll`: `TextMeshProUGUI`, `TMP_InputField` (`onEndEdit`, …), `TMP_Dropdown`, `TMP_Settings`,
  and `TMP_DefaultControls.CreateText/CreateButton/CreateInputField/CreateDropdown/CreateScrollbar`.
- `InputSystemUIInputModule` (`AssignDefaultActions`, `point`, `leftClick`, `scrollWheel`).

The game's own UI is uGUI + TMP with several `EventSystem` + `InputSystemUIInputModule` pairs (`GameRulesMenu`,
`GameRulesValuesMenu`, …). Its font, sprites and prefabs can be reached from live objects:
- `GameManager.instance.inGameMenu.obstacleSelectionLabel.font`
- `inGameMenu.obstacleSelectionElementPrefab` (the card)
- `ObstacleManager.instance.allowedObstacleDescriptions`
- `InputDeviceManager.GetIcon(device, path, pressed)` (key and button sprites)

**Runtime unknown:** whether an `EventSystem` is active during a race. The prototype logs it and creates one with
`InputSystemUIInputModule` if it is missing.

## 4. Camera takeover and release

- `CameraUtils.CameraManager` is a per-level-scene singleton. It has `playerCamera1..4` (Unity `Camera`),
  `playerVirtualCamera1..4` (`CinemachineCameraSwitcher`) and
  `GetCamerasFromIndex(localIndex) → (Camera, CinemachineCameraSwitcher)`.
  - `Refresh()` sets split-screen viewport rects: 1 player full screen, 2 players stacked, 3–4 players quarters.
  - `snapshotCamera` + `TakeSnapshotOfObject(target, rt, tex, …)` renders an object to a texture. **This can
    produce palette thumbnails.**
- `CinemachineCameraSwitcher` has:
  - a `CinemachineBrain brain`;
  - four vcam arrays: `drivingCameras`, `obstacleCameras`, `spectatorCameras`, `handCameras`. The active camera is
    picked by `Priority` 1 versus 0.
  - `EnableObstacleMode()`: obstacle vcam to priority 1, the others to 0.
  - `DisableObstacleMode(switchToHand, instant)`: back to driving; `instant` → `CameraManager.RequestCutBlend()`.
  - `ObstacleFollow` / `ObstacleLookAt` setters, which write every obstacle vcam's `Follow`/`LookAt`.
  - `SwitchCamera(ctx)`, which cycles the obstacle vcams while `CameraManager.IsObstaclePlacementViewEnabled`.
- `CinemachineOrbitalInputBind` sits on the switcher. It has `RotateX(ctx)` (orbit), `RotateY(ctx)` (pitch),
  `Zoom(ctx)`, `SetZoomDistance`, `Reset`, `ResetWithInvertedZ`, `SetIsLocked`. The game binds `LookAroundXZ` →
  `RotateX`, `Zoom` → `Obstacle.CameraZoom` → `Zoom`, and `VerticalZoom` → `RotateY` (`PlayerData.BindToObstacle`).
- **Placement camera (game feel), used by the prototype's F7:**
  1. Point `ObstacleFollow`/`ObstacleLookAt` at an editor-owned "cursor target" transform.
  2. Call `EnableObstacleMode()`.
  3. Forward `LookAroundXZ`/`Zoom`/`VerticalZoom` to the orbital bind.
  4. `ResetWithInvertedZ()` + `SetZoomDistance(bounds.extents.magnitude + 1)`, as in
     `Obstacle.SetDefaultOrbitalZoomDistance`.
  5. To release: restore the old follow targets, then `DisableObstacleMode(instant: true)`.
- **Free fly (F6):** `switcher.brain.enabled = false`, then move the `Camera` transform yourself. Set
  `brain.enabled = true` to release; Cinemachine blends back.
- **Split-screen:** each local player has its own camera and switcher. `ScreenPointToRay` respects the camera's
  viewport rect. The editor should still be single-player. Optionally set `playerCamera1.rect` to full screen while
  editing, and restore it through `CameraManager.Refresh()`.

## 5. Picking and ghost preview

- `Camera.ScreenPointToRay(Vector3)` is present in the runtime (unstripped) CoreModule, and in the stripped one too.
  `Physics.Raycast(Ray, out RaycastHit, float, int, QueryTriggerInteraction)`, `RaycastAll` and
  `RaycastNonAlloc` are present in the stripped PhysicsModule. So are `RaycastHit.collider/point/normal/distance`
  and `Collider.enabled/bounds/Raycast(Ray, out hit, dist)`.
  - Still missing, as before: `MeshCollider.sharedMesh`, `Collider.includeLayers`, `Physics.SyncTransforms`.
- **Layers:**
  - Built pieces keep their tile colliders on **Default (0)**, each with its SurfaceInfo, plus `RoadCombined_*`
    copies on **16**.
  - Pick with mask `1 << 0`, then `hit.collider.GetComponentInParent<LevelTileObject>()`. Walk up to the direct
    child of `MapBuilder.LastRoot`; its name is `"{index}:{pieceId}"`, which gives the `PieceRef` index.
  - Masking out 16 avoids double hits on the copies. Masking out 3 / 6 / 28–31 avoids hitting cars.
  - For "place on surface", use `GameManager.instance.floorLayer`, as the game's Shift surface snap does
    (`Obstacle.LateUpdate`: ray down 11 m from 1 m above).
- **Ghost preview:**
  1. `Instantiate(template.Prototype)`. Prototypes are inactive, so configure the copy before activating it.
  2. Disable all `Collider`s and set the layer to 2 (Ignore Raycast).
  3. `Renderer.materials` gives per-renderer copies. `Material.color`, `SetColor(string, Color)` and
     `HasProperty` exist.
  4. Tile shader `Shader Graphs/Surface`: whether it has `_BaseColor`/`_Color` and transparency is a runtime check.
     The prototype logs the shader's property list.
- **Better: the game's own preview materials.**
  - `ObstacleManager.instance.invalidPlacementMaterial`, `surfaceSwapPreviewMaterialValid/Invalid` and
    `animatedObstaclePreviewMaterial` are what the game uses for invalid and preview overlays.
  - It draws them with `Graphics.RenderMesh(in RenderParams, mesh, submesh, matrix)` each frame
    (`Obstacle.RenderEffect`). That call is present in the runtime CoreModule.
  - Drawing the ghost with those materials gives the game's exact look, with no material copies to clean up.

## 6. Test drive

- **InitLevel is only called from `SceneManager.LoadLevel`.** `LoadAsyncScene` skips the load when the active scene
  already has that name and runs the callback at once (`ObstacleManager.InitLevel(); LevelManager.InitLevel();
  SetState(WaitingForMapLoaded)`).
  - `SceneManager.StartLevel(level)` (host → `StartLevelClientRpc`) would re-run the whole flow. **Do not use it for
    a test drive.** `WaitingForPlayerToBeReady` after `WaitingForMapLoaded` calls `SpawnPlayers()`, which
    instantiates new player cars, while the old ones only die with a scene unload.
- **Recommended in-place rebuild (host, solo):**
  1. Set `InitLevelPatch.PendingMap = editorDoc`. Use a fresh object per test: the prefix compares by reference and
     otherwise logs "already built".
  2. Call `LevelManager.InitLevel()`. The prefix sees the same `LevelDefinition`, so it runs `MapBuilder.UndoLast()`
     then `Build(beforeInit: true)`. After that, `LevelDefinition.Init()` rebuilds the tile lookup, runs
     `RefreshScene()` and runs `HandleInSceneObstacles()`. That last step is safe to repeat:
     `SpawnInSceneObstacles` clears its list after the first time.
  3. Then reset the race objects: `levelDefinition.ResetCheckPoints()` (also `ResetScorePointZones`,
     `ResetSpeedCameras`), as `GameManager.ResetPlayers` does.
  - `MapSync.AnnounceBeforeBuild()` runs on the host; harmless when solo.
- **Spawn at a chosen position:**
  - `player.controller.Teleport(pos, rot, rot * Vector3.forward, Vector3.zero, Vector3.zero)` + `Revive()`. This is
    the call `GameManager.PlacePlayerAtSpawn` uses.
  - The time-trial rewind (`GameModeStateMachineTimeTrial.HandlePlayerReset`) does the same, plus `car.rotation`,
    boost and jump phase, and `CameraManager.ResetOrbitalInputs()`.
  - To start from the map's start line: `GameManager.instance.PlacePlayerAtSpawn(player)` after the build. The
    builder has already moved the spawn points.
  - The prototype's F5 does teleport + `Revive` + `ResetInputsToPlayer` from the ghost position.
- **Run the editor in time trial.** It is solo, it has a restart/rewind flow, and nothing in the classic party
  states fights the editor.

## 7. Car path and trail

- During `PlacingObstacles` (party mode), the game calls `GameManager.DisplayPlayerRacingPositions(player,
  maxDuration)` → `playerRaceRecapDisplays[playerIndex].Display(player, maxDuration)`. `HideAllPlayerRacingPositions()`
  hides them.
- `PlayerRaceRecapDisplay`:
  - It reads `player.playerNetworking.ghost.ghostContents` (`SimpleClientData { t, p, v, r, … }`).
  - Points closer than about 1.6 m (`sqrMagnitude <= 2.5`) are thinned out.
  - A `LineRenderer` is coloured with the player's `_ColorPrimary`/`_ColorSecondary`.
  - An `inGameGhostControllerPrefab` ghost car loops the run (`GhostCarController.Simulate(loop)`).
  - `GameManager.ResetGhosts(position)` (`ResetGhosts`, X) restarts the ghost car from the segment nearest a point.
- **The data source:**
  - `PlayerNetworking.ghost` is only built in `StopRecordingGhostContents()`, at the classic `ScoreBoard` and at the
    end of a time trial.
  - Recording starts in `StartRoundCoroutine` and is wiped on reset-to-spawn (`WipeGhostContents`).
  - Live samples are `PlayerNetworking.GhostContents` (`LinkedList<ClientData>`, with `position`).
- **Reuse:**
  - After a run has ended, `DisplayPlayerRacingPositions` works as is (the prototype's F4).
  - For an editor test drive that ends whenever the user presses a key, build our own `LineRenderer` from
    `GhostContents`, copying the display's material
    (`GameManager.instance.playerRaceRecapDisplays[0].lineRenderer.sharedMaterial`).
  - Or call `StopRecordingGhostContents()` ourselves; its side effect is writing `travelledDistance` to round save
    data. Then call `Display`.

## 8. The game's obstacle placement flow (top priority)

### Classes and how they connect

```
GameModeStateMachineClassic.UpdateState
  SelectingObstacles: GameManager.GenerateObstaclesToSelect -> InGameMenu.DisplayObstacleSelection
     InGameMenu (obstacleSelectionCanvas, GridLayoutGroup, ObstacleSelectionElement cards, cursorSpawns)
     PlayerCursorNetworking (NetworkBehaviour, one per player) + PlayerCursorUiElement (a uGUI cursor)
        "Cursor" map: Move (stick/dpad/WASD/arrows, NOT the mouse) moves the cursor at 1.5 x rect/s,
        Validate (A / Space / LMB / Enter) -> InGameMenu.CheckOverlapWithObstacles -> TryToSelectObstacleDescription
        ObstacleSelectionElement.Enter/Exit = hover tilt; Init(description, affix) fills the card
  PlacingObstacles: GenerateObstaclesToPlace, SpawnPlayerObstacleHands,
     CameraManager.EnableObstaclePlacementView + ObstacleManager.EnableObstaclePlacementMode (every frame)
     Obstacle (NetworkBehaviour; spawned from ObstacleDescription.prefab) .EnableInputs -> map "ObstaclePlacement"
     PlayerData.BindToObstacle(obstacle): wires every ObstaclePlacement action to Obstacle methods, LookAround to
        CinemachineOrbitalInputBind, CameraSwitch to the switcher, OpenSettings, ResetGhosts, ToggleInputHints;
        CinemachineCameraSwitcher.EnableObstacleMode
     Obstacle.Update/LateUpdate/FixedUpdate: moves an invisible target (eased: positionEase/rotationEase),
        surface snap, ObstacleManager.ValidateObstaclePosition (fogPlane, forbidden zones) -> red overlay
     ObstacleGizmo (ObstacleManager.GetGizmosPrefab): translate/rotate gizmos, grab sphere + line,
        shadow projector (CameraManager shadow projector camera), ObstacleGizmoAnchorSnap
     PlaceObstacle (hold Enter 0.5 s) -> Place{Server,Client}Rpc -> PlayerData.PlaceObstacle -> ObstacleHand phase
     InputDeviceHintsMenu (per local player, state ObstaclePlacement): the on-screen hints, driven by
        Obstacle.GetInputRecap(); key sprites from InputDeviceManager.GetIcon
     GameManager.DisplayPlayerRacingPositions: the trails of the last round (see 7)
```

Mechanics (from `Obstacle.cs`):
- **Movement:**
  - Camera-relative on XZ (`ProjectMovement`: camera right/forward projected on the ground) at speed × 2.
  - Vertical at speed × 1.
  - Speeds: **Slow 1, Standard 8, Fast 30** m/s.
  - `EnableSpeedUp` cycles Standard → Fast → Slow.
  - Rotation speed per mode: 5 / 20 / 50 °/s × 5 (world Y), and 0.25 / 1 / 2 for free grab.
- **There is no grid and no angle snap.** The snaps are:
  - **surface snap** while Shift is held (ray down, align to the normal when rotation is Free);
  - **anchor snap** while Ctrl is held: `ObstacleGizmoAnchorSnap` shows the neighbours' anchors, and `ChangeAnchor`
    cycles them;
  - **quarter turn**: R / B rotates 90° about Y with a 0.75 s BackOut tween.
- **Rotation:**
  - Hold RMB / Alt / RT: movement input becomes rotation, and the camera is locked.
  - With rotation type Free, an LMB-drag "grab" on a bounding sphere rotates the obstacle.
  - Numpad 7/9 (dpad x) turns about world Y; numpad 1/3 (dpad y) tilts about local X.
- **Validity:** red overlay (`invalidPlacementMaterial`) below `fogPlane − 3.5` or in forbidden zones; placing is
  refused there.
- **Confirm:** *hold* Enter / Start for 0.5 s (`Hold(duration=0.5)`; `IsCurrentlyBeingPlaced` + `PlacementStartTime`
  drive a fill). No cancel or undo exists: once placed it is final, and the hand phase follows.

### Controls the editor should match (`ObstaclePlacement` map, default bindings)

| Action | Keyboard & mouse | Gamepad | Game behaviour |
|---|---|---|---|
| HorizontalAxis | W A S D / arrows | left stick | move, camera-relative |
| VerticalAxis | E up / Q down | right stick (y) | move up/down |
| EnableSpeedUp | F | X (west) | cycle speed Standard → Fast → Slow |
| EnableSnapToSurface | Shift (hold) | LB | snap to the floor below |
| EnableAnchorSnap | Ctrl (hold) | LT | anchor snap mode |
| ChangeAnchor | R / RMB / MMB | B (east) | next anchor (in anchor mode) |
| QuarterTurnRotation | R | B (east) | +90° yaw |
| EnableRotation | RMB / Alt / mouse back-forward (hold) | RT | rotate mode |
| ObstacleRotationHorizontalAxis | mouse delta / WASD / arrows | left stick | rotate (in rotate mode) |
| Grab | LMB / Space | A (south) | grab-rotate (Free) or confirm an anchor |
| RotateWorldY | Numpad 7 / 9 | dpad x | yaw |
| RotateLocalX | Numpad 1 / 3 | dpad y | pitch |
| PlaceObstacle | Enter (hold 0.5 s) | Start (hold 0.5 s) | place |
| LookAroundXZ | mouse delta / numpad 8 4 2 6 | right stick | orbit the camera |
| Zoom | mouse wheel / numpad + − | dpad right/left | zoom |
| VerticalZoom | numpad 8 / 2 | dpad | camera pitch |
| CameraSwitch | MMB / numpad 5 | RB | next obstacle vcam |
| EnableRadialMenu | MMB | Y (north) | toggle the shadow projector |
| ResetGhosts | X | R3 | restart the trail ghosts nearest the piece |
| ToggleInputHints | T | L3 | show/hide the hints |
| OpenSettings | Escape | Select | settings |

Notes on these bindings:
- **Mouse delta drives the camera orbit all the time.** Only the obstacle's own rotation is gated (behind
  EnableRotation). The prototype forwards `LookAroundXZ` the same way.
- **An editor with a visible cursor and mouse picking will probably want orbit only while RMB is held.** That is
  the one deliberate difference from the game. Keep the action, filter the mouse delta.
- **Bindings can be rebound** (`InputRebindMenu` saves overrides). Reading actions from the player's own
  `ObstaclePlacement` map keeps the user's rebinds. The prototype logs the effective paths.
- **Card selection** (`Cursor` map): Move = stick / dpad / WASD / arrows; Validate = A / Space / LMB / Enter.
  - With a mouse, `Cursor.visible` cards tilt toward the mouse (`ObstacleCollectionGridUi.Update`), but selection
    still goes through the virtual cursor.
  - `Menus` map: Navigate WASD / dpad, Validate Space / A, Cancel Esc / Backspace / B, tabs Q / E / LB / RB,
    Special F / R / Y / X.

### Options

**(a) Drive the game's own placement controller and camera with our pieces.** Not feasible cheaply.
- `PlayerData.BindToObstacle` takes an `Obstacles.Obstacle`, a `NetworkBehaviour`. Its logic depends on:
  - `IsOwner` / `IsServer`, so a spawned `NetworkObject` whose prefab is registered with `NetworkManager`;
  - `description` (`ObstacleDescription` with prefab, rotation type, …);
  - eased transforms, `ObstacleManager` registration and gizmo lookup, the per-player camera bind set in
    `Init`/`OnNetworkSpawn`;
  - placement through Server/Client RPCs into `PlayerData.PlaceObstacle`, which advances the party state machine.
- Wrapping each tile as a networked Obstacle means a custom network prefab per piece, fighting the round flow, and
  no multi-select, undo or delete.
- **The cheap, useful part of (a) is the camera rig and the action map.** Those are plain components and work
  without an Obstacle. The prototype's F7 proves it compiles.

**(b) Reuse the game's UI prefabs, styles, fonts and sprites with our own logic.** Feasible.
- **Cards:** `inGameMenu.obstacleSelectionElementPrefab` can be instantiated into our canvas. `Init(anyDescription,
  ObstacleAffixManager.None)` styles it; then apply the same scale/cardBack resets as `ObstacleCollectionGridUi.Init`
  and overwrite `nameLabel`, `descriptionLabel` and `previewImage.texture` (our thumbnail).
- **Thumbnails:** `CameraManager.TakeSnapshotOfObject` or our own RenderTexture camera.
- **Font:** `obstacleSelectionLabel.font`.
- **Key and button icons:** `InputDeviceManager.GetIcon`.
- **Ghost overlays:** `ObstacleManager` preview/invalid materials.
- **Trails:** `PlayerRaceRecapDisplay`.
- **Hint panel:** the game's per-player `InputDeviceHintsMenu` (`Show(ObstaclePlacement)`).
  - It reads `linkedPlayer.currentObstacle.GetInputRecap()`. With no obstacle that branch is skipped, so the
    hints would show statically.
  - Its labels are game strings. Use it only if it looks right at runtime; otherwise build our own hint row with
    `GetIcon` sprites.
- Risk: prefab internals (tweens, `EasedRotation`, its `LateUpdate` reading `inGameMenu.obstacleSelectionCanvas`) are
  game details that can break on an update. Wrap them in try/catch with a plain uGUI fallback.

**(c) Copy the look and controls in our own uGUI.** Always works, costs more art effort, and drifts from the game's
look. Grid snap, angle snap, multi-select, undo/redo, copy and delete are new in any option and are ours to build.

### Recommendation

Use **(b) on top of the cheap part of (a)**:
- **Controls and camera:** the player's own `ObstaclePlacement` action map, so the bindings are identical, rebinds
  are kept and the gamepad works for free. Our own controller reproduces `Obstacle`'s movement, speed modes, Shift
  surface snap, R quarter turn and hold-Enter confirm. Use the game's obstacle vcam with
  `CinemachineOrbitalInputBind` for the camera.
- **Palette:** a uGUI canvas built from code that reuses the game's obstacle **card prefab** (with our thumbnails),
  TMP font, key-icon sprites and preview materials.
- **Fallback:** keep (c) as plain uGUI with the same layout, used automatically when a game prefab or field is
  missing.

## Recommended editor architecture

```
Editor/
  EditorSession      enter/exit (host, solo, in a race or time trial); owns state and restores everything on exit
  EditorInput        borrows player.inputs: saves the map, SwitchCurrentActionMap("ObstaclePlacement"), subscribes;
                     editor-only keys (grid, undo, copy, delete, palette, test) read from Keyboard.current on keys
                     unused by that map; DeactivateInput while a TMP field has focus; re-shows the cursor each frame
  EditorCamera       orbit mode = game obstacle vcam + CinemachineOrbitalInputBind (follow = cursor target);
                     fly mode = brain off + own transform; restore = old follow, DisableObstacleMode(instant), brain on
  Cursor/Gizmo       invisible target moved like Obstacle (camera-relative, speeds 1/8/30, E/Q, Shift surface snap);
                     ghost drawn with ObstacleManager preview/invalid materials via Graphics.RenderMesh
  Picking            ScreenPointToRay + Physics.Raycast(mask Default) -> LevelTileObject -> child of the map root
                     "{i}:{id}" -> PieceRef index; floorLayer for "place on surface"
  Snapping           grid (position step, e.g. 1/5/10 m) and angle step (15/45/90) toggles + bounds-based
                     edge snap between pieces; ours, as the game has none. R = 90 deg like the game
  Palette (uGUI)     PieceTree browser (Family > shape > variant > track: ~500 tiles, too many for one card grid) with
                     a card strip of game ObstacleSelectionElement cards at the leaf level; thumbnails rendered once
                     per piece via a RenderTexture camera and cached
  Document           in-memory MapDocument + undo/redo command stack; save/load through MapSerializer
  TestDrive          new MapDocument instance -> InitLevelPatch.PendingMap -> LevelManager.InitLevel() (in-place
                     rebuild) -> ResetCheckPoints -> Teleport(start or chosen piece) + Revive -> ResetInputsToPlayer;
                     back to the editor with a key (Player map has no free binding: use our own key, e.g. F7)
  Trail              own LineRenderer from PlayerNetworking.GhostContents with the recap display's material;
                     or PlayerRaceRecapDisplay once a run has ended
```

Key choices for editor-only actions that do not clash with `ObstaclePlacement`: G (grid toggle), `[` `]` (grid
step), Delete, Ctrl+Z / Ctrl+Y, Ctrl+C / Ctrl+V, Tab (palette), F7 (editor on/off and back from a test drive).
Ctrl is `EnableAnchorSnap`; the editor owns its handlers, so this is a choice, not a conflict. LMB is select/place
(the game's `Grab`), hold Enter places as in the game, and Escape is the editor menu.

## Manual test list

Run with `[Debug] EditorSpike = true`, solo, in a time trial or classic race. Read `LogOutput.log` (`[Spike]` lines).

1. On load: `[Spike] IMGUI:` shows Label/Box/skin = yes and Button/TextField/Window/BeginScrollView = NO;
   `Keyboard.current` and `Mouse.current` are true; legacy `GetKey` = False.
2. F7 enters placement mode:
   - the car stops and does not respond to W/A/S/D or Space;
   - Escape opens nothing;
   - the log shows the previous map `Player`, then the `binding ObstaclePlacement/...` lines (check them against
     the table above, including any user rebinds).
3. In F7:
   - W/A/S/D move the ghost relative to the camera, E/Q move it up and down;
   - F cycles the speed (shown in the overlay); Shift snaps it to the road; R turns it 90°;
   - the mouse orbits, the wheel zooms, numpad 8/2 pitch;
   - the gamepad does the same.
4. In F7 the mouse cursor stays visible (the `LateUpdate` re-show beats `InGameMenu.HideCursor`), and clicking the
   uGUI button logs "uGUI button clicked". The log names the EventSystem used, or says one was created.
5. The TMP input field accepts typing. Note whether W/A/S/D also move the ghost while it has focus: expected yes,
   which is why the editor must `DeactivateInput` while a field has focus.
6. The game's obstacle card renders in the panel with the game look; the log shows `game obstacle card
   instantiated`.
7. Ghost:
   - the log shows `shader ... _BaseColor=? _Color=? props=[...]`;
   - the ghost is tinted (or not);
   - the mouse ray log never hits the ghost;
   - the mouse ray over a built piece logs `layer 0` and the tile name.
8. Leaving F7 (press F7 again):
   - the camera returns to driving with a cut;
   - the car drives again; the log shows action map `Player`;
   - the cursor hides again within 0.1 s.
9. F6 free camera: fly with W/A/S/D/Q/E, look with right mouse, Shift is faster; the car does not move. F6 again:
   the camera blends back to the car.
10. F7 then F5: the car appears at the ghost, upright, facing the ghost's yaw, and drives.
11. After a finished run (classic ScoreBoard or the end of a time trial), F4 shows the line and the ghost car; F4
    again hides them. During a run with no finished ghost, the log shows `ghost samples=0`.
12. Not yet prototyped (needs code next): in-place rebuild via `LevelManager.InitLevel()` with a new `PendingMap`
    instance while racing. Check that the pieces are swapped, there are no duplicate in-scene obstacles,
    checkpoints and finish work, and surface swap still resolves.
13. Instantiating `ObstacleManager.instance.obstacleGizmosPrefab` with `Initialize(ghost, player, target)` and no
    current obstacle: do the translate arrows follow the ghost without exceptions?
14. Check that `InputDeviceHintsMenuManager.GetMenu(0).Show(ObstaclePlacement)` with no current obstacle shows the
    placement hints.

## Concerns

- The editor only works inside a running race: `CameraManager` lives in the level scene, and the car and
  `PlayerInput` are needed. Edit in time trial, solo, on the host.
- Game-side re-assertions (cursor hiding, `ResetInputsToPlayer`, `EnableObstaclePlacementView` in party states) mean
  the editor must own its state every frame or patch those calls.
- Reusing game prefabs couples us to private UI internals. Every reuse needs a plain-uGUI fallback.
- `PlayerRaceRecapDisplay` needs a finished `PlayerGhost`. A live test-drive trail needs our own line from
  `GhostContents`.
- The game has no grid or angle snap, so "like the game" covers movement, speeds, surface snap and quarter turn;
  grid and angle snap are additions.
