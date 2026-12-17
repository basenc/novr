using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;

namespace NOVR.VrUi;

[DefaultExecutionOrder(-1000)]
public class VrUiCursor: NOVRBehaviour
{
    public static VrUiCursor? Instance { get; private set; }
    public static VrUiCursor? I => Instance;
    private static int _instanceCount;
    private int _instanceId;

    public bool IsActive => _cursor != null && _cursor.activeSelf;
    public Vector3 CursorPosition => _cursor != null ? _cursor.transform.position : Vector3.zero;

    protected override void Awake()
    {
        base.Awake();
        var mode = (RuntimeInputMode)PlayerPrefs.GetInt(ModePreference);
        PreferredMode = System.Enum.IsDefined(typeof(RuntimeInputMode), mode)
            ? mode : RuntimeInputMode.Auto;
        foreach (CursorAction action in System.Enum.GetValues(typeof(CursorAction)))
        {
            var key = (KeyCode)PlayerPrefs.GetInt($"NOVR.{action}");
            _buttons[action] = System.Enum.IsDefined(typeof(KeyCode), key)
                ? key : KeyCode.None;
        }
        _runtimeMode = PreferredMode;

        _instanceId = ++_instanceCount;
        if (Instance != null && Instance != this)
            if (NOVRPlugin.LogSource != null)
                NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] WARNING: Instance already set (id={Instance._instanceId}), overwriting with new instance id={_instanceId}");
        Instance = this;
        if (NOVRPlugin.LogSource != null)
            NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] Awake id={_instanceId} name={name} parent={(transform.parent != null ? transform.parent.name : "<none>")}");
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            if (NOVRPlugin.LogSource != null)
                NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] OnDestroy id={_instanceId}");
        }
    }

    private Texture2D? _texture;
    private const float DefaultProjectionDistance = 5;
    private const float CursorCanvasScale = 0.001f;
    private const int CursorTextureSize = 64;
    private const float CursorRingRadius = 12f;
    private const float CursorRingThickness = 4f;
    private const float CursorIdlePulseScale = 0.035f;
    private const float CursorIdlePulseSpeed = 5.5f;
    private const float CursorHoverScale = 1.18f;
    private const float CursorPressedScale = 0.84f;
    private const float CursorClickPulseScale = 0.22f;
    private const float CursorClickPulseDuration = 0.18f;
    private const float CursorAnimationLerpSpeed = 24f;
    private static readonly Color CursorNormalColor = new Color32(100, 200, 100, 255);
    private static readonly Color CursorHoverColor = new Color32(155, 255, 175, 255);
    private static readonly Color CursorPressedColor = new Color32(255, 224, 92, 255);
    private static readonly Color CursorMouseNormalColor = new Color32(110, 180, 240, 255);
    private static readonly Color CursorMouseHoverColor = new Color32(170, 215, 255, 255);
    private static readonly Color CursorMousePressedColor = new Color32(255, 180, 220, 255);
    private GameObject? _cursor;
    private RectTransform? _cursorRectTransform;
    private Canvas? _cursorCanvas;
    private RawImage? _cursorImage;
    private bool _cursorOverInteractive;
    private float _lastCursorClickTime = -100f;
    private bool _hasProjectionReferenceOverride;
    private Quaternion _projectionReferenceRotation = Quaternion.identity;

    internal bool PrimaryButtonPressed { get; private set; }
    internal bool PrimaryButtonHeld { get; private set; }
    internal bool CapturingButton { get; set; }
    internal bool ScrollButtonHeld { get; private set; }
    private GameObject? _scrollTarget;
    private int _scrollDirection;
    private float _nextScrollTime;
    private bool _isOffscreen;
    private Canvas? _activeCanvas;
    private bool _hasActiveCanvas;
    private Ray _lastProbeRay;
    private Vector3 _lastCursorTargetPos;
    private string _lastCanvasName = "";
    
    // Paired-diagnostic snapshots for VirtualMouse feed-vs-consume debugging
    private int _feedFrame;
    private Vector2 _feedScreenPoint;
    private Vector3 _feedCameraPos;
    private Quaternion _feedCameraRot;
    private float _feedProjM00, _feedProjM11, _feedProjM02, _feedProjM12;
    private Vector3 _feedCursorWorldPos;

    // Controller input mode
    private bool _controllerModeActive;
    private bool _triggerIsPressed;

    private Vector3 _controllerOrigin;
    private Quaternion _controllerRotation;

    // Throttled diagnostic logging
    private float _lastDiagLogTime = -100f;
    private const float DiagLogInterval = 1f;
    private static int _diagFrameCounter;

    private const string ModePreference = "NOVR.CursorInputMode";
    // Keep these names stable: they form the PlayerPrefs keys.
    internal enum CursorAction { HeadClick, ScrollUp, ScrollDown, QuickRecenter }
    private readonly Dictionary<CursorAction, KeyCode> _buttons = new();
    public enum RuntimeInputMode { Auto = 0, Mouse = 1, Controller = 2, Head = 3 }
    internal RuntimeInputMode PreferredMode { get; private set; }

    private RuntimeInputMode _runtimeMode;

    // Angular dead-zone for controller ray — suppresses cursor movement when the
    // ray direction changes by less than this threshold, killing idle shimmer.
    private const float ControllerDeadZoneDegrees = 0.3f;
    private Vector3 _lastControllerRayLocalDir;
    private bool _hasLastControllerRay;

    // Direct pointer event state
    private PointerEventData? _pointerEventData;
    private readonly List<RaycastResult> _pointerHits = new();
    private int _pointerInputFrame = -1;
    private GameObject? _hovered;
    private GameObject? _pointerPress;
    private bool _wasLeftDown;

    // Standard UI input module references — disabled normally, re-enabled when the
    // original game's control mapper (non-VR screen) is open so mouse clicks work.
    private StandaloneInputModule? _standaloneInputModule;
    private UnityEngine.InputSystem.UI.InputSystemUIInputModule? _inputSystemUIInputModule;

    public Camera? UiCamera
    {
        get
        {
            return APIBus.CockpitHudCamera;
        }
    }
    
    
    public Vector2 GetScreenPoint()
    {
        var camera = UiCamera;
        if (_cursor == null || camera == null)
        {
            _isOffscreen = true;
            return Vector2.zero;
        }

        Vector3 screenPoint = camera.WorldToScreenPoint(
            _cursor.transform.position);

        if (screenPoint.z <= 0f)
        {
            _isOffscreen = true;
            return Vector2.zero;
        }

        _isOffscreen = false;
        return new Vector2(
            Mathf.Clamp(screenPoint.x, 0f, camera.pixelWidth),
            Mathf.Clamp(screenPoint.y, 0f, camera.pixelHeight));
    }

    public bool IsControllerModeActive => _controllerModeActive;

    public RuntimeInputMode RuntimeMode => _runtimeMode;

    public void SetRuntimeMode(RuntimeInputMode mode)
    {
        _runtimeMode = mode;
    }

    internal void SetPreferredMode(RuntimeInputMode mode)
    {
        PreferredMode = mode;
        SetRuntimeMode(mode);
        PlayerPrefs.SetInt(ModePreference, (int)mode);
    }

    internal KeyCode GetButton(CursorAction action) => _buttons[action];

    internal bool TrySetButton(CursorAction action, KeyCode key)
    {
        if (key != KeyCode.None &&
            ((_buttons[action] != key && _buttons.ContainsValue(key)) ||
             (action == CursorAction.QuickRecenter &&
              key == ModConfiguration.Instance.RecenterShortcut.Value)))
            return false;

        _buttons[action] = key;
        PlayerPrefs.SetInt($"NOVR.{action}", (int)key);
        return true;
    }

    public void SetProjectionReferenceRotation(Quaternion referenceRotation)
    {
        _projectionReferenceRotation = referenceRotation;
        _hasProjectionReferenceOverride = true;
    }

    public void ClearProjectionReferenceRotation()
    {
        _hasProjectionReferenceOverride = false;
    }

    public void SimulateLeftClick()
    {
        // A binding can also send Select during the same pointer gesture.
        if (_pointerInputFrame != Time.frameCount && !_wasLeftDown)
            ForwardMapClickIfNeeded();
    }


    private void Start()
    {
        _texture = CreateCursorTexture();
        if (NOVRPlugin.LogSource != null)
            NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] Start id={_instanceId}");
    }

    private void Update()
    {
        if (!Application.isFocused)
        {
            CancelPointer();
            return;
        }

        if (Time.frameCount < 120 || Time.frameCount % 120 == 0)
            if (_standaloneInputModule == null || _inputSystemUIInputModule == null)
                DisableStandardUIModule();

        UpdateStandardUIModuleState();
        if (_texture == null) return;

        var mouse = Mouse.current;
        bool headMode = _runtimeMode == RuntimeInputMode.Head;
        if (!headMode) CheckModeToggleRequests(mouse);

        bool controllerAvailable = !headMode &&
            VrControllerInput.TryGetDominantHand(out _controllerOrigin,
                out _controllerRotation, out _triggerIsPressed);
        _controllerModeActive = controllerAvailable &&
            _runtimeMode is RuntimeInputMode.Controller or RuntimeInputMode.Auto;

        // Throttled diagnostic — show current mode + pose state once per second.
        // Gated behind VerboseDiagnostics to avoid string allocations during normal play.
        if (ModConfiguration.Instance != null && ModConfiguration.Instance.VerboseDiagnostics.Value)
        {
            float diagNow = Time.unscaledTime;
            if (diagNow - _lastDiagLogTime > DiagLogInterval)
            {
                _lastDiagLogTime = diagNow;
                string branch = headMode ? "HEAD" :
                    _controllerModeActive ? "CONTROLLER" : "MOUSE";
                string cursorPosStr = (_cursor != null) ? _cursor.transform.position.ToString() : "<null>";
                string cursorActiveStr = (_cursor != null) ? _cursor.activeSelf.ToString() : "<null>";
                string msg = $"[VrUiCursor] mode='{PreferredMode}' " +
                    $"runtime={_runtimeMode} ctrlAvail={controllerAvailable} " +
                    $"branch={branch} ctrlPos={_controllerOrigin} " +
                    $"cursorPos={cursorPosStr} cursorActive={cursorActiveStr} " +
                    $"trigger={_triggerIsPressed} _hasActiveCanvas={_hasActiveCanvas}";
                if (NOVRPlugin.LogSource != null) NOVRPlugin.LogSource.LogMessage(msg);
                else Debug.Log(msg);
            }
        }

        var camera = UiCamera;
        if (camera == null || (!_controllerModeActive && !IsRealCursorVisible()) ||
            (headMode && GameManager.controlMapper?.isOpen == true))
        {
            CancelPointer();
            return;
        }

        if (headMode)
        {
            var head = camera.transform;
            UpdateCursorRay(camera, new Ray(head.position, head.forward));
            var click = GetButton(CursorAction.HeadClick);
            bool assigned = !CapturingButton && click != KeyCode.None;
            bool pressed = mouse?.leftButton.wasPressedThisFrame == true ||
                (assigned && Input.GetKeyDown(click));
            bool held = mouse?.leftButton.isPressed == true ||
                (assigned && Input.GetKey(click));
            // Treat overlapping inputs as one press. Ignore held keys on focus gain.
            PrimaryButtonPressed = pressed && !_wasLeftDown;
            PrimaryButtonHeld = pressed || (_wasLeftDown && held);
        }
        else if (_controllerModeActive)
        {
            UpdateCursorAnglesFromController();
            PrimaryButtonPressed = _triggerIsPressed && !_wasLeftDown;
            PrimaryButtonHeld = _triggerIsPressed;
        }
        else if (mouse != null)
        {
            UpdateCursorRay(camera, MouseRay(camera, mouse));
            PrimaryButtonPressed = mouse.leftButton.wasPressedThisFrame;
            PrimaryButtonHeld = mouse.leftButton.isPressed;
        }
        else
        {
            CancelPointer();
            return;
        }

        Vector2 screenPoint = GetScreenPoint();
        if (!IsActive || _isOffscreen)
        {
            CancelPointer();
            return;
        }

        _feedFrame = Time.frameCount;
        _feedScreenPoint = screenPoint;
        _feedCursorWorldPos = CursorPosition;
        _feedCameraPos = camera.transform.position;
        _feedCameraRot = camera.transform.rotation;
        var p = camera.projectionMatrix;
        _feedProjM00 = p.m00; _feedProjM11 = p.m11;
        _feedProjM02 = p.m02; _feedProjM12 = p.m12;

        FirePointerEvents(screenPoint, PrimaryButtonHeld);
        UpdateCursorAnimation(PrimaryButtonPressed, PrimaryButtonHeld);
    }

    private void CancelPointer()
    {
        _activeCanvas = null;
        _hasActiveCanvas = false;
        VrCanvasHitTester.LastActiveCanvas = null;
        PrimaryButtonPressed = false;
        PrimaryButtonHeld = false;
        ScrollButtonHeld = false;
        _scrollTarget = null;
        _scrollDirection = 0;
        if (_cursor != null && _cursor.activeSelf) _cursor.SetActive(false);

        // Send exit and release without a click target.
        if (_hovered != null || _wasLeftDown)
            FirePointerEvents(Vector2.zero, false);
        _wasLeftDown = false;
        _pointerPress = null;
        _hovered = null;
    }

    private void CheckModeToggleRequests(Mouse? mouse)
    {
        if (mouse != null && mouse.leftButton.wasPressedThisFrame
            && _runtimeMode != RuntimeInputMode.Mouse)
        {
            _runtimeMode = RuntimeInputMode.Mouse;
            return;
        }

        bool triggerPressedThisFrame =
            VrControllerInput.GetTriggerWasPressedThisFrame(XRNode.RightHand) ||
            VrControllerInput.GetTriggerWasPressedThisFrame(XRNode.LeftHand);
        if (triggerPressedThisFrame && _runtimeMode != RuntimeInputMode.Controller)
        {
            _runtimeMode = RuntimeInputMode.Controller;
        }
    }

    private void SendScroll(PointerEventData pointer, GameObject? graphic)
    {
        bool enabled = !CapturingButton && graphic != null &&
            GameManager.controlMapper?.isOpen != true;
        var up = GetButton(CursorAction.ScrollUp);
        var down = GetButton(CursorAction.ScrollDown);
        bool upHeld = enabled && up != KeyCode.None && Input.GetKey(up);
        bool downHeld = enabled && down != KeyCode.None && Input.GetKey(down);
        ScrollButtonHeld = upHeld || downHeld;

        int direction = upHeld == downHeld ? 0 : upHeld ? 1 : -1;
        var delta = enabled ? Input.mouseScrollDelta : Vector2.zero;
        var target = direction != 0 || delta != Vector2.zero
            ? ExecuteEvents.GetEventHandler<IScrollHandler>(graphic) : null;

        // Repeat only on the list where the physical press started.
        if (direction != 0 && target != null)
        {
            bool pressed = Input.GetKeyDown(direction > 0 ? up : down);
            bool repeat = target == _scrollTarget && direction == _scrollDirection &&
                Time.unscaledTime >= _nextScrollTime;
            if (pressed || repeat)
            {
                delta.y += direction;
                _scrollTarget = target;
                _scrollDirection = direction;
                _nextScrollTime = Time.unscaledTime + (pressed ? 0.4f : 0.1f);
            }
        }
        if (target != _scrollTarget || direction != _scrollDirection)
        {
            _scrollTarget = null;
            _scrollDirection = 0;
        }

        if (target != null && delta != Vector2.zero)
        {
            pointer.scrollDelta = delta;
            ExecuteEvents.Execute(target, pointer, ExecuteEvents.scrollHandler);
        }
    }

    private void FirePointerEvents(Vector2 screenPoint, bool isLeftDown)
    {
        if (isLeftDown || _wasLeftDown)
            _pointerInputFrame = Time.frameCount;

        var es = EventSystem.current;
        if (es == null) return;

        var ped = _pointerEventData;
        if (ped == null)
        {
            ped = new PointerEventData(es);
            _pointerEventData = ped;
        }

        ped.position = screenPoint;
        ped.delta = Vector2.zero;
        ped.scrollDelta = Vector2.zero;
        ped.button = PointerEventData.InputButton.Left;

        var (hit, current) = _activeCanvas != null && _hasActiveCanvas
            ? RaycastPointer(es, ped, _activeCanvas.rootCanvas)
            : default;
        ped.pointerCurrentRaycast = hit;

        // Hover enter / exit — use hierarchy-walking version
        if (current != _hovered)
        {
            // Exit old hierarchy
            if (_hovered != null)
            {
                ExecuteEvents.ExecuteHierarchy(_hovered, ped, ExecuteEvents.pointerExitHandler);
            }
            _hovered = current;
            // Enter new hierarchy
            if (current != null)
            {
                ExecuteEvents.ExecuteHierarchy(current, ped, ExecuteEvents.pointerEnterHandler);
            }
        }

        _cursorOverInteractive = false;
        if (current != null)
        {
            var selectable = current.GetComponent<Selectable>();
            if (selectable != null)
                _cursorOverInteractive = true;
        }

        SendScroll(ped, hit.gameObject);

        // Click handling
        if (isLeftDown)
        {
            if (!_wasLeftDown)
            {
                _pointerPress = current;
                ped.pressPosition = screenPoint;
                ped.pointerPress = current;
                ped.pointerPressRaycast = ped.pointerCurrentRaycast;
                ped.clickTime = Time.unscaledTime;
                ped.clickCount = 1;
                if (current != null)
                {
                    ExecuteEvents.ExecuteHierarchy(current, ped, ExecuteEvents.pointerDownHandler);
                }
            }
            else
            {
                if (_pointerPress != null && _pointerPress == current)
                {
                    ExecuteEvents.ExecuteHierarchy(_pointerPress, ped, ExecuteEvents.dragHandler);
                }
            }
        }
        else if (_wasLeftDown)
        {
            if (_pointerPress != null)
            {
                ExecuteEvents.ExecuteHierarchy(_pointerPress, ped, ExecuteEvents.pointerUpHandler);
                if (_pointerPress == current)
                {
                    ExecuteEvents.ExecuteHierarchy(_pointerPress, ped, ExecuteEvents.pointerClickHandler);
                    ped.clickCount++;
                }
                else
                {
                    ExecuteEvents.ExecuteHierarchy(_pointerPress, ped, ExecuteEvents.initializePotentialDrag);
                }
            }
            _pointerPress = null;
            ped.pointerPress = null;
            ped.pointerPressRaycast = default;
        }

        _wasLeftDown = isLeftDown;
    }

    private (RaycastResult Hit, GameObject? Target) RaycastPointer(
        EventSystem es, PointerEventData pointer, Canvas root)
    {
        // TMP places the list and its blocker on separate child canvases.
        es.RaycastAll(pointer, _pointerHits);
        (RaycastResult Hit, GameObject? Target) firstIcon = default;
        foreach (var hit in _pointerHits)
        {
            if (hit.module is not GraphicRaycaster raycaster ||
                raycaster.GetComponent<Canvas>().rootCanvas != root)
                continue;

            var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(
                hit.gameObject);
            var icon = target?.GetComponent<global::MapIcon>();
            if (icon == null)
            {
                if (target == null && IsMapDecoration(hit.gameObject))
                    continue;

                return firstIcon.Hit.isValid
                    ? firstIcon
                    : (hit, target ?? hit.gameObject);
            }

            if (!IsInteractiveIcon(icon)) continue;
            if (icon is global::AirbaseMapIcon airbase && CanSpawnAt(airbase))
                return (hit, target);
            if (!firstIcon.Hit.isValid)
                firstIcon = (hit, target);
        }

        return firstIcon;
    }

    private static bool IsMapDecoration(GameObject graphic)
    {
        var map = graphic.GetComponentInParent<global::DynamicMap>();
        return map != null && map.iconLayer != null &&
               graphic.transform.IsChildOf(map.iconLayer.transform);
    }

    private static bool IsInteractiveIcon(global::MapIcon icon) =>
        icon.isActiveAndEnabled && icon.iconImage != null &&
        icon.iconImage.isActiveAndEnabled && icon.iconImage.raycastTarget;

    private static bool CanSpawnAt(global::AirbaseMapIcon icon)
    {
        var aircraft = SceneSingleton<CombatHUD>.i?.aircraft;
        return (aircraft == null || aircraft.disabled) &&
               GameManager.gameResolution != GameResolution.Defeat &&
               icon.airbase != null && icon.airbase.AnyHangarsAvailable();
    }


    private bool DisableStandardUIModule()
    {
        bool foundAny = false;
        bool verbose = ModConfiguration.Instance != null && ModConfiguration.Instance.VerboseDiagnostics.Value;

        if (_standaloneInputModule == null)
        {
            _standaloneInputModule = FindObjectOfType<StandaloneInputModule>();
            if (_standaloneInputModule != null)
            {
                if (verbose && NOVRPlugin.LogSource != null)
                    NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] Disabling StandaloneInputModule (enabled={_standaloneInputModule.enabled}) on {_standaloneInputModule.gameObject.name}");
                _standaloneInputModule.enabled = false;
                foundAny = true;
            }
        }
        else if (_standaloneInputModule.enabled)
        {
            _standaloneInputModule.enabled = false;
            foundAny = true;
        }

        if (_inputSystemUIInputModule == null)
        {
            _inputSystemUIInputModule = FindObjectOfType<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            if (_inputSystemUIInputModule != null)
            {
                if (verbose && NOVRPlugin.LogSource != null)
                    NOVRPlugin.LogSource.LogMessage($"[VrUiCursor] Disabling InputSystemUIInputModule (enabled={_inputSystemUIInputModule.enabled}) on {_inputSystemUIInputModule.gameObject.name}");
                _inputSystemUIInputModule.enabled = false;
                foundAny = true;
            }
        }
        else if (_inputSystemUIInputModule.enabled)
        {
            _inputSystemUIInputModule.enabled = false;
            foundAny = true;
        }

        return foundAny;
    }

    private void UpdateStandardUIModuleState()
    {
        if (_standaloneInputModule == null && _inputSystemUIInputModule == null)
            return;

        var controlMapperOpen = GameManager.controlMapper != null && GameManager.controlMapper.isOpen;

        if (_standaloneInputModule != null)
            _standaloneInputModule.enabled = controlMapperOpen;
        if (_inputSystemUIInputModule != null)
            _inputSystemUIInputModule.enabled = controlMapperOpen;
    }

    private Ray MouseRay(Camera camera, Mouse mouse)
    {
        var mousePos = mouse.position.ReadValue();

        Transform anchor = GetAnchorTransform();
        Vector3 probeOrigin = anchor != null ? anchor.position : camera.transform.position;
        Quaternion referenceRotation = GetProjectionReferenceRotation();

        // Compute mouse-driven world direction
        float cursorPitch = Mathf.Lerp(-45f, 45f, Mathf.Clamp01(mousePos.y / Screen.height));
        float cursorYaw = Mathf.Lerp(-65f, 65f, Mathf.Clamp01(mousePos.x / Screen.width));
        Vector3 localDir = Quaternion.Euler(-cursorPitch, cursorYaw, 0f) * Vector3.forward;
        Vector3 worldDir = referenceRotation * localDir;

        return new Ray(probeOrigin, worldDir);
    }

    private void UpdateCursorRay(Camera camera, Ray probeRay)
    {
        EnsureCursorCanvas(camera);
        if (_cursor == null || _cursorRectTransform == null) return;
        if (!_cursor.activeSelf) _cursor.SetActive(true);
        _lastProbeRay = probeRay;

        // Find the first canvas plane the ray intersects (no rect clamping)
        if (VrCanvasHitTester.RaycastCanvasPlanes(probeRay, out var hit))
        {
            _activeCanvas = hit.Canvas;
            _hasActiveCanvas = true;
            _lastCanvasName = hit.Canvas.name;
            _lastCursorTargetPos = hit.WorldPoint;
            VrCanvasHitTester.LastActiveCanvas = hit.Canvas;

            _cursor.transform.position = hit.WorldPoint;
            var rt = hit.Canvas.GetComponent<RectTransform>();
            _cursor.transform.rotation = Quaternion.LookRotation(rt.forward, rt.up);
        }
        else
        {
            _hasActiveCanvas = false;
            _activeCanvas = null;
            VrCanvasHitTester.LastActiveCanvas = null;
            _lastCanvasName = "(none)";
            _cursor.SetActive(false);
        }
    }

    private void UpdateCursorAnglesFromController()
    {
        var camera = UiCamera;
        if (camera == null) return;

        EnsureCursorCanvas(camera);
        if (_cursor == null || _cursorRectTransform == null)
            return;

        if (!_cursor.activeSelf)
        {
            _cursor.SetActive(true);
            _hasLastControllerRay = false;
        }

        Vector3 localDir = _controllerRotation * Vector3.forward;
        Ray probeRay = new Ray(_controllerOrigin, localDir);
        _lastProbeRay = probeRay;

        if (VrCanvasHitTester.RaycastCanvasPlanes(probeRay, out var hit))
        {
            // Angular dead-zone: suppress cursor update when the ray direction
            // hasn't moved enough, preventing idle jitter from shifting the cursor.
            if (_hasLastControllerRay)
            {
                float angleDeg = Vector3.Angle(_lastControllerRayLocalDir, localDir);
                if (angleDeg < ControllerDeadZoneDegrees)
                {
                    // Keep previous cursor position and canvas, but still update
                    // the probe ray for the laser visual.
                    _lastControllerRayLocalDir = localDir;
                    // return; // DISABLED: dead-zone + OneEuro filter kept deltas < 0.3 deg/frame, pinning cursor
                }
            }

            _hasLastControllerRay = true;
            _lastControllerRayLocalDir = localDir;

            _activeCanvas = hit.Canvas;
            _hasActiveCanvas = true;
            _lastCanvasName = hit.Canvas.name;
            _lastCursorTargetPos = hit.WorldPoint;
            VrCanvasHitTester.LastActiveCanvas = hit.Canvas;

            _cursor.transform.position = hit.WorldPoint;
            var rt = hit.Canvas.GetComponent<RectTransform>();
            _cursor.transform.rotation = Quaternion.LookRotation(rt.forward, rt.up);
        }
        else
        {
            _hasActiveCanvas = false;
            _activeCanvas = null;
            VrCanvasHitTester.LastActiveCanvas = null;
            _lastCanvasName = "(none)";
            _cursor.SetActive(false);
            _hasLastControllerRay = false;
        }
    }

    private Quaternion GetProjectionReferenceRotation()
    {
        if (_hasProjectionReferenceOverride)
        {
            return _projectionReferenceRotation;
        }

        var camera = UiCamera;
        return camera != null ? camera.transform.rotation : Quaternion.identity;
    }

    private Transform GetAnchorTransform()
    {
        if (_hasProjectionReferenceOverride)
        {
            return APIBus.CockpitHudReference?.transform;
        }
        return null;
    }
    
    private void EnsureCursorCanvas(Camera uiCaptureCamera)
    {
        if (_cursor != null)
        {
            if (_cursorImage != null)
            {
                _cursorImage.texture = _texture;
            }
            return;
        }

        _cursor = new GameObject("VrUiCursorCanvas");
        _cursor.transform.localScale = Vector3.one * CursorCanvasScale;
        _cursorCanvas = _cursor.AddComponent<Canvas>();
        _cursorCanvas.renderMode = RenderMode.WorldSpace;
        _cursorCanvas.planeDistance = Mathf.Max(uiCaptureCamera.nearClipPlane + 0.01f, 0.11f);
        _cursorCanvas.overrideSorting = true;
        _cursorCanvas.sortingOrder = short.MaxValue;
        _cursorCanvas.pixelPerfect = true;

        _cursorRectTransform = _cursor.GetComponent<RectTransform>();
        _cursorRectTransform.sizeDelta = new Vector2(CursorTextureSize, CursorTextureSize);
        _cursorImage = _cursor.AddComponent<RawImage>();
        _cursorImage.raycastTarget = false;
        _cursorImage.texture = _texture;
        _cursorImage.color = CursorNormalColor;
        LayerHelper.SetLayerRecursive(_cursor.transform, LayerHelper.GetVrUiLayer());
    }

    
    private void UpdateCursorAnimation(bool wasPressed, bool isPressed)
    {
        if (_cursor == null || _cursorImage == null) return;

        if (wasPressed)
        {
            _lastCursorClickTime = Time.unscaledTime;
        }

        var idlePulse = Mathf.Sin(Time.unscaledTime * CursorIdlePulseSpeed) * CursorIdlePulseScale;
        var clickProgress = Mathf.Clamp01((Time.unscaledTime - _lastCursorClickTime) / CursorClickPulseDuration);
        var clickPulse = clickProgress < 1f
            ? Mathf.Sin((1f - clickProgress) * Mathf.PI) * CursorClickPulseScale
            : 0f;

        var targetVisualScale = 1f + idlePulse + clickPulse;
        if (_cursorOverInteractive)
        {
            targetVisualScale *= CursorHoverScale;
        }
        if (isPressed)
        {
            targetVisualScale *= CursorPressedScale;
        }

        var targetScale = Vector3.one * (CursorCanvasScale * targetVisualScale);
        _cursor.transform.localScale = Vector3.Lerp(_cursor.transform.localScale, targetScale, Time.unscaledDeltaTime * CursorAnimationLerpSpeed);

        var targetColor = CursorNormalColor;
        if (_cursorOverInteractive)
        {
            targetColor = CursorHoverColor;
        }
        if (isPressed)
        {
            targetColor = CursorPressedColor;
        }
        if (_runtimeMode == RuntimeInputMode.Mouse)
        {
            if (isPressed)
                targetColor = CursorMousePressedColor;
            else if (_cursorOverInteractive)
                targetColor = CursorMouseHoverColor;
            else
                targetColor = CursorMouseNormalColor;
        }

        _cursorImage.color = Color.Lerp(_cursorImage.color, targetColor, Time.unscaledDeltaTime * CursorAnimationLerpSpeed);
    }


    private static bool IsRealCursorVisible() => Cursor.visible && Cursor.lockState != CursorLockMode.Locked;

    private static Texture2D CreateCursorTexture()
    {
        var texture = new Texture2D(CursorTextureSize, CursorTextureSize, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var colors = new Color32[CursorTextureSize * CursorTextureSize];
        var center = new Vector2((CursorTextureSize - 1) * 0.5f, (CursorTextureSize - 1) * 0.5f);
        var innerRadius = CursorRingRadius - CursorRingThickness * 0.5f;
        var outerRadius = CursorRingRadius + CursorRingThickness * 0.5f;
        var transparent = new Color32(0, 0, 0, 0);

        for (var y = 0; y < CursorTextureSize; y++)
        {
            for (var x = 0; x < CursorTextureSize; x++)
            {
                var distanceFromCenter = Vector2.Distance(new Vector2(x, y), center);
                var isRing = distanceFromCenter >= innerRadius && distanceFromCenter <= outerRadius;
                colors[y * CursorTextureSize + x] = isRing ? Color.white : transparent;
            }
        }

        texture.SetPixels32(colors);
        texture.Apply();
        return texture;
    }

    public void ForwardMapClickIfNeeded()
    {
        if (_activeCanvas == null || !_hasActiveCanvas) return;
        if (_activeCanvas.name != "MapCanvas") return;
        if (_hovered != null && _hovered.GetComponent<global::MapIcon>() == null &&
            _hovered.GetComponent<IPointerClickHandler>() != null) return;

        var dynamicMap = SceneSingleton<global::DynamicMap>.i;
        if (dynamicMap == null) return;

        var mapImage = dynamicMap.mapImage;
        if (mapImage == null) return;
        var mapImageRect = mapImage.GetComponent<RectTransform>();
        if (mapImageRect == null) return;

        var rectSize = mapImageRect.rect.size;
        if (rectSize.x < 1f || rectSize.y < 1f) return;

        var camera = APIBus.CockpitHudCamera;
        if (camera == null) return;

        var cursorScreenPoint = GetScreenPoint();
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                mapImageRect, cursorScreenPoint, camera, out var cursorLocal))
        {
            return;
        }

        var cursorNorm = new Vector2(cursorLocal.x / rectSize.x, cursorLocal.y / rectSize.y);
        float maxRadius = ModConfiguration.Instance != null
            ? ModConfiguration.Instance.MapClickMaxRadius.Value
            : 0.05f;
        float maxRadiusSqr = maxRadius * maxRadius;

        var icons = UnityEngine.Object.FindObjectsOfType<global::MapIcon>();
        global::MapIcon? closest = null;
        float closestSqr = float.MaxValue;

        foreach (var icon in icons)
        {
            if (icon == null || !IsInteractiveIcon(icon)) continue;
            if (icon is global::AirbaseMapIcon airbase && !CanSpawnAt(airbase))
                continue;

            Vector2 iconScreenPoint = camera.WorldToScreenPoint(
                icon.iconImage.transform.position);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    mapImageRect, iconScreenPoint, camera, out var iconLocal))
            {
                continue;
            }

            var iconNorm = new Vector2(iconLocal.x / rectSize.x, iconLocal.y / rectSize.y);
            float sqr = (iconNorm - cursorNorm).sqrMagnitude;

            if (sqr < closestSqr)
            {
                closestSqr = sqr;
                closest = icon;
            }
        }

        if (closest != null && closestSqr <= maxRadiusSqr)
            closest.ClickIcon(global::MapIcon.ClickSource.Mouse);
    }
}
