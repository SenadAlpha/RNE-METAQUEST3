using System;
using System.Collections;
using System.Collections.Generic;
using Meta.XR;
using Meta.XR.MRUtilityKit;
using UnityEngine;

public enum MRAppMode
{
    Main,
    Scan
}

public class MRAppManager : MonoBehaviour
{
    const float FrontendHideDelay = 0.65f;
    static readonly Rect CaptureViewport = new(0.27f, 0.31f, 0.46f, 0.38f);

    CameraCaptureManager _capture;
    DocumentScanner _scanner;
    SpatialAnchorManager _anchors;
    PhotoAnchorController _photos;
    TextEditorManager _texts;
    MRAppExecute _execute;
    Transform _controller;
    Transform _frontendRoot;
    Transform _contextRoot;
    Transform _captureHudRoot;
    LineRenderer _ray;
    MRHoverOutline _worldHover;
    MRHoverOutline _selectionOutline;
    readonly List<Collider> _frontendColliders = new();
    readonly List<MRWidget> _widgets = new();
    MRWidget _hoveredWidget;
    MRWidget _pressedWidget;
    MRNote _selected;
    Transform _grabbed;
    MRNote _grabbedNote;
    float _grabDistance;
    Quaternion _grabControllerRotation;
    Quaternion _grabObjectRotation;
    Vector3 _grabStartPosition;
    Vector3 _grabStartScale;
    bool _grabUsesTrigger;
    bool _moveMode;
    Ray _currentPointerRay;
    bool _scaling;
    float _scaleStartRadius;
    Vector3 _scaleStartValue;
    bool _wallPlacementActive;
    bool _wallPoseValid;
    Vector3 _wallStartPosition;
    Quaternion _wallStartRotation;
    float _frontendMissTime;
    TouchScreenKeyboard _keyboard;
    TextMesh _keyboardTarget;
    string _keyboardOriginalText;
    MRNote _keyboardCreatedNote;
    Coroutine _hapticRoutine;
    EnvironmentRaycastManager _environmentRaycast;

    public event Action<MRAppMode> ModeChanged;
    public event Action<MRNote> SelectionChanged;
    public event Action<string> StatusChanged;

    public MRAppMode Mode { get; private set; } = MRAppMode.Main;
    public MRNote Selected => _selected;
    public bool FrontendVisible => _frontendRoot != null && _frontendRoot.gameObject.activeSelf;
    public Transform FrontendRoot => _frontendRoot;
    public Transform ContextRoot => _contextRoot;
    public bool ContextVisible => _contextRoot != null && _contextRoot.gameObject.activeSelf;
    public bool MoveMode => _moveMode;
    public bool CanCaptureScan => _scanner != null && _scanner.HasDetectedDocument;

    public void Initialize(
        CameraCaptureManager capture,
        DocumentScanner scanner,
        SpatialAnchorManager anchors,
        PhotoAnchorController photos,
        TextEditorManager texts)
    {
        _capture = capture;
        _scanner = scanner;
        _anchors = anchors;
        _photos = photos;
        _texts = texts;
        _environmentRaycast = FindFirstObjectByType<EnvironmentRaycastManager>();
        if (_environmentRaycast == null && EnvironmentRaycastManager.IsSupported)
            _environmentRaycast = gameObject.AddComponent<EnvironmentRaycastManager>();

        OVRCameraRig rig = FindFirstObjectByType<OVRCameraRig>();
        _controller = rig != null ? rig.rightControllerAnchor : Camera.main?.transform;

        _frontendRoot = new GameObject("Frontend").transform;
        _frontendRoot.SetParent(transform, false);
        _frontendRoot.gameObject.SetActive(false);
        _contextRoot = new GameObject("Component Context Toolbar").transform;
        _contextRoot.SetParent(transform, false);
        _contextRoot.gameObject.SetActive(false);

        BuildPointerVisuals();
        BuildCaptureHud();
        _scanner.OnScanComplete += HandleScanComplete;
        _scanner.OnDocumentDetectionChanged += HandleDocumentDetectionChanged;
        _photos.OnPhotoCreated += Select;
        _texts.OnTextCreated += Select;
    }

    public void AttachExecute(MRAppExecute execute)
    {
        _execute = execute;
        _execute.Rebuild(Mode);
    }

    void OnDestroy()
    {
        if (_scanner != null) _scanner.OnScanComplete -= HandleScanComplete;
        if (_scanner != null) _scanner.OnDocumentDetectionChanged -= HandleDocumentDetectionChanged;
        if (_photos != null) _photos.OnPhotoCreated -= Select;
        if (_texts != null) _texts.OnTextCreated -= Select;
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }

    void Update()
    {
        if (_controller == null)
            return;

        _currentPointerRay = new Ray(_controller.position, _controller.forward);

        if (_wallPlacementActive)
        {
            UpdateWallPlacement(_currentPointerRay);
            UpdatePointer(_currentPointerRay, 3f);
            PollKeyboard();
            return;
        }

        if (Mode == MRAppMode.Scan)
        {
            if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
                CaptureScan();
            else if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch))
                CancelScan();
            return;
        }

        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            if (FrontendVisible) HideFrontend();
            else ShowFrontend(_currentPointerRay);
        }

        bool hasUiHit = RaycastFrontend(_currentPointerRay, out RaycastHit uiHit);
        RaycastHit worldHit = default;
        bool hasWorldHit = !hasUiHit && Physics.Raycast(_currentPointerRay, out worldHit, 10f);
        RaycastHit hit = hasUiHit ? uiHit : worldHit;
        bool hasHit = hasUiHit || hasWorldHit;

        UpdateFrontendHover(hasUiHit ? uiHit.collider.GetComponentInParent<MRWidget>() : null);

        if (FrontendVisible)
        {
            bool mainHit = hasUiHit && uiHit.collider.transform.IsChildOf(_frontendRoot);
            if (mainHit || _grabbed == _frontendRoot)
                _frontendMissTime = 0f;
            else
                _frontendMissTime += Time.deltaTime;
            if (_frontendMissTime > FrontendHideDelay && _grabbed != _frontendRoot)
                HideFrontend();
        }

        UpdatePointer(_currentPointerRay, hasHit ? hit.distance : 2f);
        Collider noteTarget = hasWorldHit &&
                              worldHit.collider.GetComponentInParent<MRNote>() != null
            ? worldHit.collider
            : null;
        _worldHover.SetTarget(noteTarget);

        bool triggerDown = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        bool triggerHeld = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        bool triggerUp = OVRInput.GetUp(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);

        if (triggerDown && hasHit)
        {
            if (hasUiHit)
            {
                MRWidget widget = uiHit.collider.GetComponentInParent<MRWidget>();
                PulseHaptic(0.18f, 0.045f);
                widget?.Press();
                _pressedWidget = widget;
            }
            else
            {
                MRNote note = worldHit.collider.GetComponentInParent<MRNote>();
                if (note != null)
                {
                    Select(note);
                    if (_moveMode && !note.IsAnchored)
                    {
                        BeginGrab(note.transform, note, worldHit.distance, true);
                    }
                }
            }
        }

        if (triggerHeld)
            _pressedWidget?.Hold();
        if (triggerUp)
        {
            _pressedWidget?.Release();
            _pressedWidget = null;
        }

        if (OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch) && hasHit)
        {
            if (hasUiHit && uiHit.collider.transform.IsChildOf(_frontendRoot))
            {
                BeginGrab(_frontendRoot, null, uiHit.distance, false);
            }
            else if (hasWorldHit)
            {
                MRNote note = worldHit.collider.GetComponentInParent<MRNote>();
                if (note != null && !note.IsAnchored)
                {
                    Select(note);
                    BeginGrab(note.transform, note, worldHit.distance, false);
                }
            }
        }

        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch))
        {
            CancelCurrentAction();
            PollKeyboard();
            return;
        }

        UpdateGrab(_currentPointerRay);
        PollKeyboard();
    }

    void LateUpdate()
    {
        PositionContextToolbar();
    }

    public GameObject CreatePanel(string name, Vector2 size, float radius, Color color)
    {
        GameObject panel = MRWidgetFactory.CreateRoundedPanel(_frontendRoot, name, size, radius, color);
        RegisterFrontendCollider(panel.GetComponent<Collider>());
        return panel;
    }

    public GameObject CreateContextPanel(string name, Vector2 size, float radius, Color color)
    {
        GameObject panel = MRWidgetFactory.CreateRoundedPanel(_contextRoot, name, size, radius, color);
        RegisterFrontendCollider(panel.GetComponent<Collider>());
        return panel;
    }

    public MRWidget AddButton(
        Transform parent,
        string id,
        Vector3 localPosition,
        Vector2 size,
        string label,
        Action action,
        Color? normal = null,
        Color? hover = null,
        Color? pressed = null)
    {
        MRWidget widget = MRWidgetFactory.CreateButton(
            parent, id, localPosition, size, label, action, normal, hover, pressed);
        _widgets.Add(widget);
        RegisterFrontendCollider(widget.Collider);
        return widget;
    }

    public MRWidget AddHoldButton(
        Transform parent,
        string id,
        Vector3 localPosition,
        Vector2 size,
        string label,
        Action begin,
        Action hold,
        Action release)
    {
        MRWidget widget = AddButton(parent, id, localPosition, size, label, begin);
        widget.ConfigureHold(hold, release);
        return widget;
    }

    public TextMesh AddLabel(
        Transform parent,
        string name,
        string text,
        Vector3 localPosition,
        float size,
        Color color,
        TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        return MRWidgetFactory.CreateLabel(parent, name, text, localPosition, size, color, anchor);
    }

    public Coroutine Animate(
        Transform target,
        Vector3 from,
        Vector3 to,
        float duration,
        AnimationCurve curve = null)
    {
        return StartCoroutine(AnimateRoutine(target, from, to, duration, curve));
    }

    public void ClearFrontend()
    {
        UpdateFrontendHover(null);
        _frontendColliders.RemoveAll(c => c == null || c.transform.IsChildOf(_frontendRoot));
        _widgets.RemoveAll(w => w == null || w.transform.IsChildOf(_frontendRoot));
        for (int i = _frontendRoot.childCount - 1; i >= 0; i--)
            Destroy(_frontendRoot.GetChild(i).gameObject);
    }

    public void ClearContext()
    {
        _frontendColliders.RemoveAll(c => c == null || c.transform.IsChildOf(_contextRoot));
        _widgets.RemoveAll(w => w == null || w.transform.IsChildOf(_contextRoot));
        for (int i = _contextRoot.childCount - 1; i >= 0; i--)
            Destroy(_contextRoot.GetChild(i).gameObject);
    }

    public void ShowContext()
    {
        if (_selected == null)
            return;
        _contextRoot.gameObject.SetActive(true);
        PositionContextToolbar();
    }

    public void HideContext()
    {
        _contextRoot.gameObject.SetActive(false);
    }

    public void ShowFrontend(Ray pointerRay)
    {
        _execute?.Rebuild(Mode);
        _frontendRoot.gameObject.SetActive(true);
        _frontendRoot.position = pointerRay.GetPoint(0.75f);
        FaceViewer(_frontendRoot);
        _frontendMissTime = 0f;

        Vector3 finalScale = Vector3.one;
        _frontendRoot.localScale = Vector3.one * 0.82f;
        Vector3 finalPosition = _frontendRoot.position;
        _frontendRoot.position -= _frontendRoot.up * 0.022f;
        Animate(_frontendRoot, _frontendRoot.localScale, finalScale, 0.16f);
        StartCoroutine(AnimatePositionRoutine(_frontendRoot, _frontendRoot.position, finalPosition, 0.18f));
    }

    public void HideFrontend()
    {
        if (_frontendRoot != null)
            _frontendRoot.gameObject.SetActive(false);
        UpdateFrontendHover(null);
        _worldHover.SetTarget(null);
        if (_grabbed == _frontendRoot)
            EndGrab();
    }

    public void SetMode(MRAppMode mode)
    {
        Mode = mode;
        _execute?.Rebuild(mode);
        ModeChanged?.Invoke(mode);
    }

    public void CreateText()
    {
        MRNote note = _texts.BeginEdit("");
        Select(note);
        OpenKeyboard(note.TextComponent, true);
        HideFrontend();
        HideContext();
    }

    public void EditSelectedText()
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            Notify("텍스트 메모를 먼저 선택하세요.");
            return;
        }
        OpenKeyboard(_selected.TextComponent, false);
        HideFrontend();
        HideContext();
    }

    public void CapturePhoto()
    {
        HideFrontend();
        HideContext();
        SetMode(MRAppMode.Scan);
        ShowCaptureHud();
        Notify("중앙 프레임 안을 맞춘 뒤 A로 촬영, B로 취소하세요.");
    }

    public void BeginScan()
    {
        CapturePhoto();
    }

    public void CaptureScan()
    {
        HideCaptureHud();
        _scanner.StopPreview();
        SetMode(MRAppMode.Main);

        bool scannedDocument = _scanner.ScanDocument(CaptureViewport);
        if (scannedDocument)
        {
            Notify("프레임 안의 종이를 스캔했습니다.");
        }
        else
        {
            _capture.CaptureScene(CaptureViewport);
            Notify("프레임 안을 사진으로 촬영했습니다.");
        }
    }

    public void CancelScan()
    {
        _scanner.StopPreview();
        HideCaptureHud();
        SetMode(MRAppMode.Main);
        Notify("촬영을 취소했습니다.");
    }

    public void ChangeSelectedAlpha(float delta)
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            Notify("텍스트 메모를 먼저 선택하세요.");
            return;
        }

        _selected.ApplyBackgroundAlpha(_selected.BackgroundAlpha + delta);
        _execute?.RefreshContext();
    }

    public void ToggleSelectedRotation()
    {
        if (_selected == null)
        {
            Notify("메모를 먼저 선택하세요.");
            return;
        }

        _selected.SetRotationEnabled(!_selected.RotationEnabled);
        _execute?.RefreshContext();
        Notify(_selected.RotationEnabled ? "자유 회전 켜짐" : "회전 잠금");
    }

    public void ToggleMoveMode()
    {
        if (_selected == null || _selected.IsAnchored)
        {
            Notify("이동 가능한 메모를 먼저 선택하세요.");
            return;
        }
        _moveMode = !_moveMode;
        _execute?.RefreshContext();
        Notify(_moveMode ? "이동 모드 — 메모를 트리거로 끌어주세요." : "이동 모드 해제");
    }

    public void BeginScaleSelected()
    {
        if (_selected == null || _selected.IsAnchored)
            return;
        if (!TryProjectToSelectedPlane(_currentPointerRay, out Vector3 point))
            return;

        _scaling = true;
        _scaleStartRadius = Mathf.Max(0.05f, Vector3.Distance(point, _selected.transform.position));
        _scaleStartValue = _selected.transform.localScale;
        _selected.SetInteractionOpacity(0.5f);
        PulseHaptic(0.2f, 0.04f);
    }

    public void UpdateScaleSelected()
    {
        if (!_scaling || _selected == null ||
            !TryProjectToSelectedPlane(_currentPointerRay, out Vector3 point))
            return;

        float radius = Vector3.Distance(point, _selected.transform.position);
        float ratio = Mathf.Clamp(radius / _scaleStartRadius, 0.25f, 4f);
        _selected.transform.localScale = ClampScale(_scaleStartValue * ratio);
    }

    public void EndScaleSelected()
    {
        if (!_scaling)
            return;
        _scaling = false;
        _selected?.RestoreInteractionOpacity();
        PulseHaptic(0.12f, 0.035f);
    }

    public void SnapSelectedToWall() => BeginWallPlacement();

    public void BeginWallPlacement()
    {
        if (_selected == null)
        {
            Notify("메모를 먼저 선택하세요.");
            return;
        }
        if (_selected.IsAnchored)
        {
            Notify("이미 고정된 메모입니다.");
            return;
        }

        if ((MRUK.Instance == null || MRUK.Instance.GetCurrentRoom() == null) &&
            _environmentRaycast == null)
        {
            Notify("벽 감지 기능을 사용할 수 없습니다. 공간 설정 또는 Depth API를 확인하세요.");
            return;
        }

        _wallPlacementActive = true;
        _wallPoseValid = false;
        _wallStartPosition = _selected.transform.position;
        _wallStartRotation = _selected.transform.rotation;
        _selected.SetInteractionOpacity(0.48f);
        _pressedWidget = null;
        HideFrontend();
        HideContext();
        Notify("벽을 조준한 뒤 트리거로 확정하세요. B 버튼은 취소입니다.");
    }

    void UpdateWallPlacement(Ray ray)
    {
        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch))
        {
            CancelWallPlacement();
            return;
        }

        bool wasValid = _wallPoseValid;
        _wallPoseValid = TryGetWallPose(ray, out Pose pose, out Vector3 normal);
        MRMaterials.SetColor(
            _ray.material,
            _wallPoseValid
                ? new Color(0.15f, 1f, 0.45f, 0.9f)
                : new Color(1f, 0.22f, 0.18f, 0.8f));

        if (_wallPoseValid)
        {
            _selected.transform.position = pose.position + normal * 0.008f;
            _selected.transform.rotation = Quaternion.LookRotation(-normal, pose.rotation * Vector3.up);
        }

        if (wasValid != _wallPoseValid)
            Notify(_wallPoseValid ? "벽 감지됨 — 트리거로 고정" : "벽을 찾는 중");

        if (_wallPoseValid &&
            OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
        {
            ConfirmWallPlacement();
        }
    }

    bool TryGetWallPose(Ray ray, out Pose pose, out Vector3 surfaceNormal)
    {
        pose = default;
        surfaceNormal = Vector3.up;
        MRUKRoom room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
        var wallFilter = new LabelFilter(
            MRUKAnchor.SceneLabels.WALL_FACE |
            MRUKAnchor.SceneLabels.INVISIBLE_WALL_FACE |
            MRUKAnchor.SceneLabels.INNER_WALL_FACE);

        if (room != null &&
            room.Raycast(ray, 10f, wallFilter, out _, out MRUKAnchor sceneWall))
        {
            pose = room.GetBestPoseFromRaycast(
                ray, 10f, wallFilter, out MRUKAnchor wallAnchor, out surfaceNormal);
            if (wallAnchor != null || sceneWall != null)
                return true;
        }

        if (_environmentRaycast != null &&
            _environmentRaycast.Raycast(ray, out EnvironmentRaycastHit depthHit, 10f) &&
            depthHit.normalConfidence >= 0.35f &&
            Mathf.Abs(Vector3.Dot(depthHit.normal, Vector3.up)) < 0.55f)
        {
            surfaceNormal = depthHit.normal.normalized;
            pose = new Pose(
                depthHit.point,
                Quaternion.LookRotation(surfaceNormal, Vector3.up));
            return true;
        }
        return false;
    }

    async void ConfirmWallPlacement()
    {
        _wallPlacementActive = false;
        _selected.RestoreInteractionOpacity();
        MRMaterials.SetColor(_ray.material, new Color(0.15f, 0.82f, 1f, 0.82f));
        OVRSpatialAnchor anchor = _selected.Kind == MRNote.NoteKind.Photo
            ? await _photos.AnchorNoteAsync(_selected, $"Photo_{DateTime.Now:HHmmss}")
            : await _texts.AnchorNoteAsync(_selected, $"Text_{DateTime.Now:HHmmss}");
        Notify(anchor != null ? "벽에 고정했습니다." : "Spatial Anchor 저장 실패");
        _execute?.RefreshContext();
        ShowContext();
    }

    void CancelWallPlacement()
    {
        _wallPlacementActive = false;
        _wallPoseValid = false;
        _selected.transform.SetPositionAndRotation(_wallStartPosition, _wallStartRotation);
        _selected.RestoreInteractionOpacity();
        MRMaterials.SetColor(_ray.material, new Color(0.15f, 0.82f, 1f, 0.82f));
        Notify("벽 고정을 취소했습니다.");
        ShowContext();
    }

    public async void DeleteSelected()
    {
        if (_selected == null)
            return;

        Transform target = _selected.transform;
        OVRSpatialAnchor anchor = FindAnchor(target);
        if (anchor != null)
        {
            if (!await _anchors.RemoveAnchorAsync(anchor))
            {
                Notify("앵커 삭제 실패");
                return;
            }
            target = anchor.transform;
        }

        Destroy(target.gameObject);
        Select(null);
        _execute?.RefreshContext();
    }

    void HandleScanComplete(Texture2D texture, string path)
    {
        _scanner.StopPreview();
        HideCaptureHud();
        SetMode(MRAppMode.Main);
        Notify("문서 원근 보정 완료");
        HideFrontend();
    }

    void HandleDocumentDetectionChanged(bool detected)
    {
        if (Mode != MRAppMode.Scan)
            return;
        _execute?.RefreshScanState();
        Notify(detected
            ? "문서 감지됨 — 촬영 가능"
            : "문서를 찾는 중 — 배경과 대비되게 맞추세요");
    }

    void Select(MRNote note)
    {
        bool changed = _selected != note;
        if (changed)
        {
            if (_scaling)
                EndScaleSelected();
            _moveMode = false;
        }
        _selected = note;
        Collider selectedCollider = note != null ? note.GetComponentInChildren<Collider>() : null;
        _selectionOutline.SetTarget(selectedCollider);
        SelectionChanged?.Invoke(note);
        if (note == null)
        {
            HideContext();
            _execute?.ClearContext();
        }
        if (changed && note != null)
            PulseHaptic(0.16f, 0.045f);
    }

    void OpenKeyboard(TextMesh target, bool createdNote)
    {
        if (target == null)
            return;
        _keyboardTarget = target;
        _keyboardOriginalText = target.text ?? string.Empty;
        _keyboardCreatedNote = createdNote ? _selected : null;
        _keyboard = TouchScreenKeyboard.Open(
            target.text ?? string.Empty,
            TouchScreenKeyboardType.Default,
            false, true, false, false,
            "메모 입력");
    }

    void PollKeyboard()
    {
        if (_keyboard == null || _keyboardTarget == null)
            return;

        if (_keyboard.status == TouchScreenKeyboard.Status.Canceled)
        {
            CancelKeyboard();
            return;
        }

        if (_keyboardTarget.text != _keyboard.text)
        {
            _keyboardTarget.text = _keyboard.text;
            MRFontProvider.Refresh(_keyboardTarget);
        }

        if (_keyboard.status != TouchScreenKeyboard.Status.Visible)
        {
            MRFontProvider.Refresh(_keyboardTarget);
            _keyboard = null;
            _keyboardTarget = null;
            _keyboardCreatedNote = null;
            _keyboardOriginalText = null;
            if (_selected != null)
                ShowContext();
        }
    }

    void CancelCurrentAction()
    {
        if (_keyboard != null)
        {
            CancelKeyboard();
            return;
        }
        if (_scaling)
        {
            if (_selected != null)
                _selected.transform.localScale = _scaleStartValue;
            EndScaleSelected();
            return;
        }
        if (_grabbed != null)
        {
            CancelGrab();
            return;
        }
        if (Mode == MRAppMode.Scan)
        {
            CancelScan();
            HideFrontend();
            return;
        }
        if (_moveMode)
        {
            _moveMode = false;
            _execute?.RefreshContext();
            Notify("이동 모드 취소");
            return;
        }
        if (FrontendVisible)
        {
            HideFrontend();
            HideContext();
            return;
        }
        if (ContextVisible)
            HideContext();
    }

    void CancelKeyboard()
    {
        if (_keyboardTarget != null && _keyboard != null)
        {
            _keyboardTarget.text = _keyboard.text ?? _keyboardTarget.text;
            MRFontProvider.Refresh(_keyboardTarget);
        }
        if (_keyboard != null)
            _keyboard.active = false;
        _keyboard = null;
        _keyboardTarget = null;
        _keyboardCreatedNote = null;
        _keyboardOriginalText = null;

        HideContext();
        Notify("텍스트 입력을 닫았습니다.");
    }

    void BuildPointerVisuals()
    {
        GameObject rayObject = new("Interaction Ray");
        _ray = rayObject.AddComponent<LineRenderer>();
        _ray.positionCount = 2;
        _ray.startWidth = 0.0025f;
        _ray.endWidth = 0.0008f;
        _ray.material = MRMaterials.CreateUnlit(new Color(0.15f, 0.82f, 1f, 0.82f));

        GameObject hoverObject = new("World Hover Affordance");
        _worldHover = hoverObject.AddComponent<MRHoverOutline>();
        _worldHover.SetStyle(new Color(0.2f, 0.9f, 1f, 1f), 0.004f);

        GameObject selectionObject = new("Selected Note Affordance");
        _selectionOutline = selectionObject.AddComponent<MRHoverOutline>();
        _selectionOutline.SetStyle(new Color(0.05f, 0.65f, 1f, 1f), 0.008f);
    }

    void BuildCaptureHud()
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;

        _captureHudRoot = new GameObject("Head Locked Capture Frame").transform;
        _captureHudRoot.SetParent(camera.transform, false);

        var frameObject = new GameObject("Capture Area");
        frameObject.transform.SetParent(_captureHudRoot, false);
        var frame = frameObject.AddComponent<LineRenderer>();
        frame.useWorldSpace = false;
        frame.loop = true;
        frame.positionCount = 4;
        frame.startWidth = 0.006f;
        frame.endWidth = 0.006f;
        frame.sortingOrder = 100;
        frame.material = MRMaterials.CreateUnlit(new Color(0.1f, 1f, 0.3f, 1f));

        const float distance = 0.8f;
        Vector3 bottomLeft = camera.transform.InverseTransformPoint(
            camera.ViewportToWorldPoint(new Vector3(CaptureViewport.xMin, CaptureViewport.yMin, distance)));
        Vector3 topLeft = camera.transform.InverseTransformPoint(
            camera.ViewportToWorldPoint(new Vector3(CaptureViewport.xMin, CaptureViewport.yMax, distance)));
        Vector3 topRight = camera.transform.InverseTransformPoint(
            camera.ViewportToWorldPoint(new Vector3(CaptureViewport.xMax, CaptureViewport.yMax, distance)));
        Vector3 bottomRight = camera.transform.InverseTransformPoint(
            camera.ViewportToWorldPoint(new Vector3(CaptureViewport.xMax, CaptureViewport.yMin, distance)));
        frame.SetPositions(new[] { bottomLeft, topLeft, topRight, bottomRight });

        Vector3 hintPosition = Vector3.Lerp(topLeft, topRight, 0.5f);
        hintPosition += Vector3.up * 0.045f;
        hintPosition.z -= 0.004f;
        TextMesh hint = MRWidgetFactory.CreateLabel(
            _captureHudRoot,
            "Capture Instructions",
            "A를 눌러 촬영    B를 눌러 취소",
            hintPosition,
            0.022f,
            new Color(0.75f, 1f, 0.8f, 1f));
        hint.GetComponent<Renderer>().sortingOrder = 101;

        _captureHudRoot.gameObject.SetActive(false);
    }

    void ShowCaptureHud()
    {
        if (_captureHudRoot == null)
            BuildCaptureHud();
        if (_captureHudRoot != null)
            _captureHudRoot.gameObject.SetActive(true);
        if (_ray != null)
            _ray.enabled = false;
        _worldHover?.SetTarget(null);
    }

    void HideCaptureHud()
    {
        if (_captureHudRoot != null)
            _captureHudRoot.gameObject.SetActive(false);
        if (_ray != null)
            _ray.enabled = true;
    }

    void UpdatePointer(Ray ray, float distance)
    {
        _ray.SetPosition(0, ray.origin);
        _ray.SetPosition(1, ray.GetPoint(distance));
    }

    bool RaycastFrontend(Ray ray, out RaycastHit closest)
    {
        closest = default;
        float distance = float.MaxValue;
        bool found = false;

        foreach (Collider collider in _frontendColliders)
        {
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                continue;
            if (collider.Raycast(ray, out RaycastHit candidate, 10f) && candidate.distance < distance)
            {
                closest = candidate;
                distance = candidate.distance;
                found = true;
            }
        }
        return found;
    }

    void UpdateFrontendHover(MRWidget widget)
    {
        if (_hoveredWidget == widget)
            return;
        _hoveredWidget?.SetHovered(false);
        _hoveredWidget = widget;
        _hoveredWidget?.SetHovered(true);
        if (_hoveredWidget != null)
            PulseHaptic(0.055f, 0.025f);
    }

    void RegisterFrontendCollider(Collider collider)
    {
        if (collider != null)
            _frontendColliders.Add(collider);
    }

    void BeginGrab(Transform target, MRNote note, float distance, bool usesTrigger)
    {
        _grabbed = target;
        _grabbedNote = note;
        _grabUsesTrigger = usesTrigger;
        _grabDistance = distance;
        _grabControllerRotation = _controller.rotation;
        _grabObjectRotation = target.rotation;
        _grabStartPosition = target.position;
        _grabStartScale = target.localScale;
        PulseHaptic(0.24f, 0.055f);
    }

    void UpdateGrab(Ray ray)
    {
        if (_grabbed == null)
            return;
        bool held = _grabUsesTrigger
            ? OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
            : OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch);
        if (!held)
        {
            EndGrab();
            return;
        }

        Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
        _grabbed.position = ray.GetPoint(_grabDistance);

        if (_grabbed == _frontendRoot)
        {
            _grabDistance = Mathf.Clamp(_grabDistance + stick.y * Time.deltaTime, 0.25f, 3f);
            _grabbed.position = ray.GetPoint(_grabDistance);
            FaceViewer(_grabbed);
            return;
        }

        float scale = 1f + stick.y * 1.25f * Time.deltaTime;
        _grabbed.localScale = ClampScale(_grabbed.localScale * scale);

        if (_grabbedNote != null && _grabbedNote.RotationEnabled)
        {
            Quaternion controllerDelta = _controller.rotation * Quaternion.Inverse(_grabControllerRotation);
            _grabbed.rotation = controllerDelta * _grabObjectRotation;
        }
    }

    void EndGrab(bool allowAutoSnap = true)
    {
        MRNote releasedNote = _grabbedNote;
        _grabbed = null;
        _grabbedNote = null;
        _grabUsesTrigger = false;
        PulseHaptic(0.12f, 0.035f);
        if (allowAutoSnap && releasedNote != null && TryAutoSnapToWall(releasedNote))
            AnchorSnappedNote(releasedNote);
    }

    void CancelGrab()
    {
        if (_grabbed != null)
        {
            _grabbed.position = _grabStartPosition;
            _grabbed.rotation = _grabObjectRotation;
            _grabbed.localScale = _grabStartScale;
        }
        EndGrab(false);
        Notify("이동 취소");
    }

    bool TryAutoSnapToWall(MRNote note)
    {
        const float snapDistance = 0.42f;
        Vector3 surfacePosition = default;
        Vector3 surfaceNormal = default;
        float closestDistance = Mathf.Infinity;

        // The released note follows a fixed-distance ray, so it may stop short of the
        // wall. Prefer the wall currently aimed at by the controller.
        if (TryGetWallPose(_currentPointerRay, out Pose aimedWallPose, out Vector3 aimedNormal))
        {
            float aimedDistance = Vector3.Distance(note.transform.position, aimedWallPose.position);
            if (aimedDistance <= 0.8f)
            {
                surfacePosition = aimedWallPose.position;
                surfaceNormal = aimedNormal;
                closestDistance = 0f;
            }
        }

        MRUKRoom room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
        if (closestDistance > snapDistance && room != null)
        {
            var wallFilter = new LabelFilter(
                MRUKAnchor.SceneLabels.WALL_FACE |
                MRUKAnchor.SceneLabels.INVISIBLE_WALL_FACE |
                MRUKAnchor.SceneLabels.INNER_WALL_FACE);
            closestDistance = room.TryGetClosestSurfacePosition(
                note.transform.position,
                out surfacePosition,
                out _,
                out surfaceNormal,
                wallFilter);
        }

        if (closestDistance > snapDistance && _environmentRaycast != null)
        {
            for (int i = 0; i < 8; i++)
            {
                float angle = i * 45f * Mathf.Deg2Rad;
                Vector3 direction = new(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                Ray ray = new(note.transform.position, direction);
                if (!_environmentRaycast.Raycast(ray, out EnvironmentRaycastHit hit, snapDistance) ||
                    hit.normalConfidence < 0.35f ||
                    Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) >= 0.55f)
                    continue;

                float distance = Vector3.Distance(note.transform.position, hit.point);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    surfacePosition = hit.point;
                    surfaceNormal = hit.normal;
                }
            }
        }

        if (closestDistance > snapDistance || surfaceNormal.sqrMagnitude < 0.5f)
            return false;

        surfaceNormal.Normalize();
        note.transform.position = surfacePosition + surfaceNormal * 0.008f;
        note.transform.rotation = Quaternion.LookRotation(-surfaceNormal, Vector3.up);
        PulseHaptic(0.45f, 0.08f);
        Notify("벽에 자동으로 붙었습니다.");
        return true;
    }

    async void AnchorSnappedNote(MRNote note)
    {
        if (note == null || note.IsAnchored)
            return;
        OVRSpatialAnchor anchor = note.Kind == MRNote.NoteKind.Photo
            ? await _photos.AnchorNoteAsync(note, $"Photo_{DateTime.Now:HHmmss}")
            : await _texts.AnchorNoteAsync(note, $"Text_{DateTime.Now:HHmmss}");
        if (anchor != null && note == _selected)
            _execute?.RefreshContext();
    }

    void PositionContextToolbar()
    {
        if (!ContextVisible || _selected == null)
            return;

        Collider collider = _selected.GetComponentInChildren<Collider>();
        if (collider == null)
            return;

        Bounds bounds = collider.bounds;
        Camera camera = Camera.main;
        float distance = camera != null
            ? Vector3.Distance(camera.transform.position, bounds.center)
            : 0.7f;
        float distanceFactor = Mathf.Clamp(distance / 0.7f, 0.8f, 2.5f);
        float offset = Mathf.Max(bounds.extents.x, bounds.extents.y) + 0.11f * distanceFactor;
        _contextRoot.position = bounds.center + _selected.transform.right * offset;
        _contextRoot.localScale = Vector3.one * (0.46f * distanceFactor);
        FaceViewer(_contextRoot);
    }

    bool TryProjectToSelectedPlane(Ray ray, out Vector3 point)
    {
        point = default;
        if (_selected == null)
            return false;

        Plane plane = new(_selected.transform.forward, _selected.transform.position);
        if (!plane.Raycast(ray, out float distance))
            return false;
        point = ray.GetPoint(distance);
        return true;
    }

    void FaceViewer(Transform target)
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;
        Vector3 away = (target.position - camera.transform.position).normalized;
        target.rotation = Quaternion.LookRotation(away, Vector3.up);
    }

    void Notify(string message)
    {
        StatusChanged?.Invoke(message);
        Debug.Log($"[MR Manager] {message}");
    }

    IEnumerator AnimateRoutine(
        Transform target,
        Vector3 from,
        Vector3 to,
        float duration,
        AnimationCurve curve)
    {
        if (target == null)
            yield break;

        curve ??= AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        float elapsed = 0f;
        while (elapsed < duration && target != null)
        {
            elapsed += Time.deltaTime;
            target.localScale = Vector3.LerpUnclamped(from, to, curve.Evaluate(Mathf.Clamp01(elapsed / duration)));
            yield return null;
        }
        if (target != null)
            target.localScale = to;
    }

    IEnumerator AnimatePositionRoutine(
        Transform target,
        Vector3 from,
        Vector3 to,
        float duration)
    {
        float elapsed = 0f;
        while (elapsed < duration && target != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            target.position = Vector3.LerpUnclamped(from, to, t);
            yield return null;
        }
        if (target != null)
            target.position = to;
    }

    void PulseHaptic(float amplitude, float duration)
    {
        if (_hapticRoutine != null)
            StopCoroutine(_hapticRoutine);
        _hapticRoutine = StartCoroutine(HapticRoutine(amplitude, duration));
    }

    IEnumerator HapticRoutine(float amplitude, float duration)
    {
        OVRInput.SetControllerVibration(0.25f, amplitude, OVRInput.Controller.RTouch);
        yield return new WaitForSeconds(duration);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        _hapticRoutine = null;
    }

    static OVRSpatialAnchor FindAnchor(Transform target)
    {
        OVRSpatialAnchor anchor = target.GetComponent<OVRSpatialAnchor>();
        return anchor != null ? anchor : target.GetComponentInParent<OVRSpatialAnchor>();
    }

    static Vector3 ClampScale(Vector3 scale)
    {
        float max = Mathf.Max(scale.x, scale.y, scale.z);
        if (max < 0.12f) return scale * (0.12f / max);
        if (max > 3f) return scale * (3f / max);
        return scale;
    }
}
