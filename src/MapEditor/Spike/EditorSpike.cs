using System;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Unity.Mono;
using CameraUtils;
using Cinemachine;
using Game;
using Game.Levels;
using MapEditor.Catalog;
using Obstacles;
using Obstacles.ObstacleAffixes;
using Player;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using World;
using UObject = UnityEngine.Object;

namespace MapEditor.Spike
{
    /// <summary>
    /// THROWAWAY prototype for docs/notes/editor-spike.md. Enabled by [Debug] EditorSpike (default false).
    /// In a race (local owner player):
    ///  F7 = placement mode: the game's own obstacle camera + "ObstaclePlacement" action map driving a ghost piece,
    ///       plus a uGUI panel built from code (game TMP font, game obstacle card prefab, TMP input field, button).
    ///  F6 = free camera: brain disabled, WASD/QE + right-mouse look on the player camera, player input deactivated.
    ///  F5 (in placement mode) = test-drive probe: leave the editor and teleport the car to the ghost position.
    ///  F4 = show the local player's last recorded run as the game's own trail (PlayerRaceRecapDisplay); again to hide.
    /// While either is on, the collider under the mouse is logged once a second. OnGUI draws an IMGUI Box/Label.
    /// </summary>
    public class EditorSpike : MonoBehaviour
    {
        public static ConfigEntry<bool> Enabled;

        public static void Init(BaseUnityPlugin plugin)
        {
            Enabled = plugin.Config.Bind("Debug", "EditorSpike", false,
                "Throwaway editor prototype (F7 placement-style editor camera, F6 free camera). Leave off.");
            if (!Enabled.Value) return;
            plugin.gameObject.AddComponent<EditorSpike>();
            Plugin.Log.LogInfo("[Spike] EditorSpike on");
        }

        private enum Mode { Off, Placement, FreeCam }
        private Mode _mode;
        private PlayerData _player;
        private Camera _cam;
        private CinemachineCameraSwitcher _switcher;
        private CinemachineOrbitalInputBind _orbital;
        private Transform _target, _prevObstacleFollow, _prevObstacleLookAt;
        private GameObject _ghost, _canvas, _ownEventSystem;
        private string _prevMap;
        private bool _prevKinematic, _prevCursorVisible;
        private CursorLockMode _prevLock;
        private Vector2 _move; private float _vert; private int _speed = 1; private bool _surfaceSnap; private float _yaw, _pitch;
        private float _nextRayLog;
        private bool _reported;
        private InputActionMap _map;
        private readonly System.Collections.Generic.List<(InputAction a, Action<InputAction.CallbackContext> h, bool all)> _subs =
            new System.Collections.Generic.List<(InputAction, Action<InputAction.CallbackContext>, bool)>();

        private void Start() => ReportApiPresence();

        private void Update()
        {
            try
            {
                var kb = Keyboard.current;
                if (kb == null) return;
                if (kb.f7Key.wasPressedThisFrame) Toggle(Mode.Placement);
                if (kb.f6Key.wasPressedThisFrame) Toggle(Mode.FreeCam);
                if (kb.f5Key.wasPressedThisFrame && _mode == Mode.Placement) TestDriveFromGhost();
                if (kb.f4Key.wasPressedThisFrame) ToggleTrail();
                if (_mode == Mode.Placement) UpdatePlacement();
                if (_mode == Mode.FreeCam) UpdateFreeCam(kb);
                if (_mode != Mode.Off && Time.unscaledTime >= _nextRayLog) { _nextRayLog = Time.unscaledTime + 1f; LogRaycast(); }
            }
            catch (Exception e) { Plugin.Log.LogError($"[Spike] update: {e}"); _mode = Mode.Off; }
        }

        // InGameMenu.OnEnable registers an InputSystem.onEvent hook that calls InGameMenu.HideCursor() (visible=false,
        // Confined) every 0.1 s outside menus, so the cursor must be re-shown every frame while editing.
        private void LateUpdate()
        {
            if (_mode == Mode.Off) return;
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        }

        private void OnGUI()
        {
            // Only Label/Box survive in the stripped IMGUIModule (no Button/Window/TextField/GUILayout groups).
            GUI.Box(new Rect(10, 10, 330, 48), "MapEditor spike (IMGUI Box)");
            GUI.Label(new Rect(18, 32, 320, 22), $"mode={_mode} speed={_speed} F7 placement / F6 free cam");
        }

        private void Toggle(Mode m)
        {
            if (_mode == m) { Exit(); return; }
            if (_mode != Mode.Off) Exit();
            _player = GameManager.Players?.FirstOrDefault(p => p && p.IsOwner && p.type == PlayerData.PlayerType.Local);
            if (_player == null || !_player.controller || CameraManager.instance == null)
            { Plugin.Log.LogWarning("[Spike] no local player/camera (enter a race first)"); return; }
            (_cam, _switcher) = CameraManager.GetCamerasFromIndex(_player.LocalIndex);
            _orbital = _switcher.GetComponent<CinemachineOrbitalInputBind>();
            if (!_reported) { _reported = true; ReportRuntime(); }

            var rb = _player.controller.sphereRigidbody;
            _prevKinematic = rb.isKinematic; rb.isKinematic = true; // car stays put while editing
            _prevCursorVisible = Cursor.visible; _prevLock = Cursor.lockState;
            Cursor.visible = true; Cursor.lockState = CursorLockMode.None;
            _prevMap = _player.inputs.currentActionMap?.name;
            _mode = m;
            if (m == Mode.Placement) EnterPlacement(); else EnterFreeCam();
            Plugin.Log.LogInfo($"[Spike] entered {m} (previous action map '{_prevMap}')");
        }

        // ---------- placement mode: game camera rig + game action map ----------
        private void EnterPlacement()
        {
            _target = new GameObject("MapEditorSpikeTarget").transform;
            _target.position = _player.controller.sphereRigidbody.position;
            _prevObstacleFollow = _switcher.ObstacleFollow; _prevObstacleLookAt = _switcher.ObstacleLookAt;
            _switcher.ObstacleFollow = _target; _switcher.ObstacleLookAt = _target;
            _switcher.EnableObstacleMode(); // obstacle vcam priority 1, driving 0 (as the game does in BindToObstacle)

            _player.inputs.SwitchCurrentActionMap("ObstaclePlacement"); // disables "Player" => car/menus get canceled
            _map = _player.inputs.currentActionMap;
            Sub("HorizontalAxis", c => _move = c.ReadValue<Vector2>(), true);
            Sub("VerticalAxis", c => _vert = c.ReadValue<Vector2>().y, true);
            Sub("LookAroundXZ", c => _orbital?.RotateX(c), true);
            Sub("Zoom", c => _orbital?.Zoom(c), true);
            Sub("VerticalZoom", c => _orbital?.RotateY(c), true);
            Sub("EnableSpeedUp", c => _speed = (_speed + 1) % 3, false); // Standard -> Fast -> Slow, as ToggleSpeedUpMode
            Sub("EnableSnapToSurface", c => _surfaceSnap = !c.canceled, true);
            Sub("QuarterTurnRotation", c => { if (_ghost) _ghost.transform.rotation = Quaternion.Euler(0, 90, 0) * _ghost.transform.rotation; }, false);
            Sub("PlaceObstacle", c => Plugin.Log.LogInfo($"[Spike] PlaceObstacle performed at {_target.position}"), false);
            Sub("Grab", c => Plugin.Log.LogInfo("[Spike] Grab performed"), false);

            SpawnGhost();
            // As Obstacle.SetDefaultOrbitalZoomDistance: reset the orbit, zoom to the piece's size.
            var b = _ghost ? Bounds(_ghost) : new Bounds(_target.position, Vector3.one * 10f);
            _orbital?.ResetWithInvertedZ();
            _orbital?.SetZoomDistance(b.extents.magnitude + 1f);
            BuildCanvas();
        }

        private void Sub(string action, Action<InputAction.CallbackContext> h, bool all)
        {
            var a = _map?.FindAction(action);
            if (a == null) { Plugin.Log.LogWarning($"[Spike] action '{action}' not found"); return; }
            a.performed += h;
            if (all) { a.started += h; a.canceled += h; }
            _subs.Add((a, h, all));
        }

        private void UpdatePlacement()
        {
            // Same feel as Obstacle.Update/ProjectMovement: camera-relative on XZ, speeds 1/8/30, horizontal x2.
            float s = _speed == 0 ? 1f : _speed == 1 ? 8f : 30f;
            var t = _cam.transform;
            var d = Vector3.ProjectOnPlane(t.right * _move.x + t.forward * _move.y, Vector3.up);
            _target.position += (d * 2f + Vector3.up * _vert) * s * Time.deltaTime;
            // Shift: Obstacle.LateUpdate's surface snap (ray down 11 m from 1 m above, GameManager.floorLayer).
            if (_surfaceSnap && GameManager.instance &&
                Physics.Raycast(_target.position + Vector3.up, Vector3.down, out var hit, 11f, GameManager.instance.floorLayer, QueryTriggerInteraction.Ignore))
                _target.position = hit.point;
            if (_ghost) _ghost.transform.position = _target.position;
        }

        private static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        private void SpawnGhost()
        {
            var cat = PieceCatalog.Instance;
            if (!cat.IsReady || cat.Count == 0) { Plugin.Log.LogWarning("[Spike] catalog not ready; no ghost"); return; }
            var info = cat.All.FirstOrDefault(p => p.Kind == PieceKind.Tile) ?? cat.All[0];
            if (!cat.TryGet(info.Id, out var tpl) || !tpl.Prototype) return;
            _ghost = UObject.Instantiate(tpl.Prototype); // prototypes are inactive: configure before activating
            _ghost.name = "MapEditorSpikeGhost";
            foreach (var c in _ghost.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var tr in _ghost.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer = 2; // Ignore Raycast
            var tint = new Color(0.3f, 0.8f, 1f, 0.5f);
            foreach (var r in _ghost.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.materials; // instantiates per-renderer copies
                foreach (var m in mats)
                {
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
                    else if (m.HasProperty("_Color")) m.color = tint;
                }
                r.materials = mats;
            }
            var any = _ghost.GetComponentInChildren<Renderer>(true)?.sharedMaterial;
            if (any) Plugin.Log.LogInfo($"[Spike] ghost '{info.Id}' shader '{any.shader.name}' _BaseColor={any.HasProperty("_BaseColor")} _Color={any.HasProperty("_Color")} props=[{ShaderProps(any.shader)}]");
            _ghost.transform.SetPositionAndRotation(_target.position, info.NativeRotation);
            _ghost.SetActive(true);
        }

        private static string ShaderProps(Shader s)
        {
            int n = s.GetPropertyCount();
            return string.Join(",", Enumerable.Range(0, n).Select(i => s.GetPropertyName(i)));
        }

        // ---------- uGUI panel built from code ----------
        private void BuildCanvas()
        {
            if (EventSystem.current == null)
            {
                _ownEventSystem = new GameObject("MapEditorSpikeEventSystem", typeof(EventSystem));
                _ownEventSystem.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
                Plugin.Log.LogInfo("[Spike] no EventSystem: created one with InputSystemUIInputModule");
            }
            _canvas = new GameObject("MapEditorSpikeCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 500;
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080);

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_canvas.transform, false);
            var prt = (RectTransform)panel.transform;
            prt.anchorMin = new Vector2(0, 0); prt.anchorMax = new Vector2(0, 1); prt.pivot = new Vector2(0, 0.5f);
            prt.sizeDelta = new Vector2(420, -140); prt.anchoredPosition = new Vector2(10, 0);
            panel.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            var vlg = panel.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 12, 12); vlg.spacing = 8; vlg.childControlHeight = false; vlg.childForceExpandHeight = false;

            var font = GameManager.instance?.inGameMenu?.obstacleSelectionLabel?.font ?? TMP_Settings.defaultFontAsset;
            var res = new TMP_DefaultControls.Resources();
            var title = TMP_DefaultControls.CreateText(res); title.transform.SetParent(panel.transform, false);
            var tt = title.GetComponent<TextMeshProUGUI>(); tt.text = "Map editor spike"; tt.fontSize = 32; if (font) tt.font = font;
            ((RectTransform)title.transform).sizeDelta = new Vector2(396, 40);

            var button = TMP_DefaultControls.CreateButton(res); button.transform.SetParent(panel.transform, false);
            var bt = button.GetComponentInChildren<TextMeshProUGUI>(); bt.text = "Test button"; if (font) bt.font = font;
            button.GetComponent<Button>().onClick.AddListener(() => Plugin.Log.LogInfo("[Spike] uGUI button clicked"));

            var input = TMP_DefaultControls.CreateInputField(res); input.transform.SetParent(panel.transform, false);
            ((RectTransform)input.transform).sizeDelta = new Vector2(396, 40);
            var field = input.GetComponent<TMP_InputField>();
            foreach (var t in input.GetComponentsInChildren<TMP_Text>(true)) if (font) t.font = font;
            field.onEndEdit.AddListener(s => Plugin.Log.LogInfo($"[Spike] input field: '{s}'"));

            TryAddGameCard(panel.transform);
            Plugin.Log.LogInfo($"[Spike] canvas built (font '{(font ? font.name : "none")}', EventSystem '{EventSystem.current?.name}' module '{EventSystem.current?.currentInputModule?.GetType().Name}')");
        }

        private static void TryAddGameCard(Transform parent)
        {
            try
            {
                var prefab = GameManager.instance?.inGameMenu?.obstacleSelectionElementPrefab;
                var desc = ObstacleManager.instance?.allowedObstacleDescriptions?.FirstOrDefault();
                if (!prefab || !desc) { Plugin.Log.LogWarning("[Spike] no obstacle card prefab/description"); return; }
                var go = UObject.Instantiate(prefab.gameObject, parent);
                var el = go.GetComponentInChildren<Menus.UI.ObstacleSelectionElement>();
                el.Init(desc, ObstacleAffixManager.None);
                // Same resets as ObstacleCollectionGridUi.Init (cards start hidden for their deal-in animation).
                el.visualMainContainer.localScale = Vector3.one; el.mainShadow.localScale = Vector3.one;
                el.cardWidth.localScale = Vector3.one; el.nameContainer.localScale = Vector3.one;
                el.typeIcon.rectTransform.parent.localScale = Vector3.one;
                el.moveTypeIcon.rectTransform.parent.localScale = Vector3.one;
                el.rotateTypeIcon.rectTransform.parent.localScale = Vector3.one;
                el.bodyTypeIcon.rectTransform.parent.localScale = Vector3.one;
                el.cardBack.gameObject.SetActive(false);
                var c = el.nameLabel.color; c.a = 1; el.nameLabel.color = c;
                el.nameLabel.text = "R024B101 (piece)";
                el.descriptionLabel.text = "Our piece on the game's obstacle card";
                go.AddComponent<LayoutElement>().preferredHeight = 360;
                Plugin.Log.LogInfo($"[Spike] game obstacle card instantiated from '{prefab.name}' using description '{desc.name}'");
            }
            catch (Exception e) { Plugin.Log.LogError($"[Spike] game card failed: {e}"); }
        }

        // ---------- free camera ----------
        private void EnterFreeCam()
        {
            _player.inputs.DeactivateInput(); // disables the current map; car callbacks get 'canceled'
            if (_switcher.brain) _switcher.brain.enabled = false;
            var e = _cam.transform.eulerAngles; _yaw = e.y; _pitch = e.x;
        }

        private void UpdateFreeCam(Keyboard kb)
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                var d = mouse.delta.ReadValue() * 0.15f;
                _yaw += d.x; _pitch = Mathf.Clamp(_pitch - d.y, -89f, 89f);
            }
            var t = _cam.transform;
            t.rotation = Quaternion.Euler(_pitch, _yaw, 0);
            var v = Vector3.zero;
            if (kb.wKey.isPressed) v += t.forward; if (kb.sKey.isPressed) v -= t.forward;
            if (kb.dKey.isPressed) v += t.right; if (kb.aKey.isPressed) v -= t.right;
            if (kb.eKey.isPressed) v += Vector3.up; if (kb.qKey.isPressed) v -= Vector3.up;
            float s = kb.leftShiftKey.isPressed ? 60f : 15f;
            t.position += v * s * Time.unscaledDeltaTime;
        }

        // ---------- test drive / trail probes ----------
        private void TestDriveFromGhost()
        {
            var pos = _target ? _target.position : Vector3.zero;
            var rot = _ghost ? Quaternion.Euler(0, _ghost.transform.eulerAngles.y, 0) : Quaternion.identity;
            var player = _player;
            Exit(); // restores the "Player" map, camera and rigidbody first
            if (!player || !player.controller) return;
            // Same call the game uses in PlacePlayerAtSpawn; Revive in case the car was dead.
            player.controller.Teleport(pos + Vector3.up * 1f, rot, rot * Vector3.forward, Vector3.zero, Vector3.zero);
            player.controller.Revive();
            player.ResetInputsToPlayer();
            Plugin.Log.LogInfo($"[Spike] test drive: car teleported to {pos}");
        }

        private bool _trailShown;
        private void ToggleTrail()
        {
            var gm = GameManager.instance;
            var player = GameManager.Players?.FirstOrDefault(p => p && p.IsOwner && p.type == PlayerData.PlayerType.Local);
            if (!gm || !player || !player.playerNetworking) return;
            if (_trailShown) { gm.HideAllPlayerRacingPositions(); _trailShown = false; return; }
            var ghost = player.playerNetworking.ghost;
            Plugin.Log.LogInfo($"[Spike] trail: ghost samples={(ghost.ghostContents?.Length ?? 0)} duration={ghost.duration:F1}s");
            if (ghost.ghostContents == null || ghost.ghostContents.Length == 0) return; // recorded only once a run ends
            gm.DisplayPlayerRacingPositions(player, ghost.duration);
            _trailShown = true;
        }

        // ---------- restore ----------
        private void Exit()
        {
            var m = _mode; _mode = Mode.Off;
            try
            {
                foreach (var (a, h, all) in _subs) { a.performed -= h; if (all) { a.started -= h; a.canceled -= h; } }
                _subs.Clear(); _map = null; _move = Vector2.zero; _vert = 0; _surfaceSnap = false;
                if (m == Mode.Placement && _switcher)
                {
                    _switcher.ObstacleFollow = _prevObstacleFollow; _switcher.ObstacleLookAt = _prevObstacleLookAt;
                    _switcher.DisableObstacleMode(instant: true);
                }
                if (m == Mode.FreeCam && _switcher && _switcher.brain) _switcher.brain.enabled = true;
                if (_player && _player.inputs)
                {
                    _player.inputs.ActivateInput();
                    _player.inputs.SwitchCurrentActionMap(string.IsNullOrEmpty(_prevMap) ? "Player" : _prevMap);
                }
                if (_player && _player.controller) _player.controller.sphereRigidbody.isKinematic = _prevKinematic;
                Cursor.visible = _prevCursorVisible; Cursor.lockState = _prevLock;
                if (_ghost) Destroy(_ghost); if (_target) Destroy(_target.gameObject);
                if (_canvas) Destroy(_canvas); if (_ownEventSystem) Destroy(_ownEventSystem);
                Plugin.Log.LogInfo($"[Spike] left {m}; action map now '{_player?.inputs?.currentActionMap?.name}'");
            }
            catch (Exception e) { Plugin.Log.LogError($"[Spike] exit: {e}"); }
        }

        // ---------- probes ----------
        private void LogRaycast()
        {
            var mouse = Mouse.current;
            if (mouse == null || !_cam) return;
            var ray = _cam.ScreenPointToRay(mouse.position.ReadValue());
            if (Physics.Raycast(ray, out var hit, 5000f, ~0, QueryTriggerInteraction.Ignore))
            {
                var tile = hit.collider.GetComponentInParent<LevelTileObject>(true);
                Plugin.Log.LogInfo($"[Spike] mouse ray hit '{hit.collider.name}' layer {hit.collider.gameObject.layer} tile '{(tile ? tile.name : "-")}' at {hit.point} d={hit.distance:F1}");
            }
            else Plugin.Log.LogInfo("[Spike] mouse ray hit nothing");
        }

        private static void ReportApiPresence()
        {
            string Has(Type t, string name, params Type[] args)
            {
                var m = args.Length == 0 ? (MemberInfo)t.GetMethod(name, BindingFlags.Public | BindingFlags.Static) ?? t.GetProperty(name, BindingFlags.Public | BindingFlags.Static)
                                         : t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null);
                return $"{t.Name}.{name}={(m != null ? "yes" : "NO")}";
            }
            Plugin.Log.LogInfo("[Spike] IMGUI: " + string.Join(" ", new[]
            {
                Has(typeof(GUI), "Label", typeof(Rect), typeof(string)), Has(typeof(GUI), "Box", typeof(Rect), typeof(string)),
                Has(typeof(GUI), "Button", typeof(Rect), typeof(string)), Has(typeof(GUI), "TextField", typeof(Rect), typeof(string)),
                Has(typeof(GUI), "Window"), Has(typeof(GUI), "skin"), Has(typeof(GUILayout), "BeginScrollView"),
                Has(typeof(GUILayout), "Button"), Has(typeof(GUILayout), "Label"),
            }));
            var input = typeof(Keyboard).Assembly;
            Plugin.Log.LogInfo($"[Spike] InputSystem {input.GetName().Version}: Keyboard.current={(Keyboard.current != null)} Mouse.current={(Mouse.current != null)}");
            var legacy = Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule");
            Plugin.Log.LogInfo($"[Spike] legacy Input.GetKey(KeyCode)={(legacy?.GetMethod("GetKey", new[] { typeof(KeyCode) }) != null)} GetKeyDown(KeyCode)={(legacy?.GetMethod("GetKeyDown", new[] { typeof(KeyCode) }) != null)} mousePosition={(legacy?.GetProperty("mousePosition") != null)}");
            foreach (var asm in new[] { "UnityEngine.IMGUIModule", "UnityEngine.CoreModule", "UnityEngine.PhysicsModule", "UnityEngine.UI", "Unity.InputSystem" })
            {
                var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == asm);
                Plugin.Log.LogInfo($"[Spike] loaded {asm} from {(a == null ? "(not loaded)" : a.Location)}");
            }
        }

        private void ReportRuntime()
        {
            try
            {
                var es = EventSystem.current;
                Plugin.Log.LogInfo($"[Spike] EventSystem.current='{es?.name}' module='{es?.currentInputModule?.GetType().FullName}' all={EventSystem.current != null}");
                Plugin.Log.LogInfo($"[Spike] PlayerInput.all={PlayerInput.all.Count}; mine map='{_player.inputs.currentActionMap?.name}' uiInputModule={(_player.inputs.uiInputModule ? _player.inputs.uiInputModule.name : "none")}");
                Plugin.Log.LogInfo($"[Spike] camera '{_cam.name}' brain={(_switcher.brain ? _switcher.brain.name : "none")} orbital={(_orbital != null)} cullingMask={_cam.cullingMask}");
                foreach (var mapName in new[] { "ObstaclePlacement", "Player" })
                {
                    var map = _player.inputs.actions.FindActionMap(mapName);
                    if (map == null) continue;
                    foreach (var a in map.actions)
                        Plugin.Log.LogInfo($"[Spike] binding {mapName}/{a.name} ({a.type}{(string.IsNullOrEmpty(a.interactions) ? "" : " " + a.interactions)}): " +
                                           string.Join(", ", a.bindings.Select(b => b.isComposite ? $"[{b.effectivePath}]" : b.effectivePath + (string.IsNullOrEmpty(b.effectiveInteractions) ? "" : "{" + b.effectiveInteractions + "}"))));
                }
            }
            catch (Exception e) { Plugin.Log.LogError($"[Spike] runtime report: {e}"); }
        }
    }
}
