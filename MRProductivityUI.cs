using System;
using Meta.XR.MRUtilityKit;
using UnityEngine;

public class MRProductivityUI : MonoBehaviour
{
    const float MenuMissHideDelay = 0.35f;

    CameraCaptureManager _capture;
    DocumentScanner _scanner;
    SpatialAnchorManager _anchors;
    PhotoAnchorController _photos;
    TextEditorManager _texts;
    Transform _controller;
    Transform _menu;
    LineRenderer _rayLine;
    MRHoverOutline _hoverOutline;
    MRNote _selected;
    Transform _grabbed;
    float _grabDistance;
    float _menuMissTime;
    TouchScreenKeyboard _keyboard;
    TextMesh _keyboardTarget;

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

        var rig = FindFirstObjectByType<OVRCameraRig>();
        _controller = rig != null ? rig.rightControllerAnchor : Camera.main?.transform;

        BuildMenu();
        BuildRayAndHover();
        HideMenu();
        _photos.OnPhotoCreated += Select;
        _texts.OnTextCreated += Select;
    }

    void OnDestroy()
    {
        if (_photos != null) _photos.OnPhotoCreated -= Select;
        if (_texts != null) _texts.OnTextCreated -= Select;
    }

    void Update()
    {
        if (_controller == null)
            return;

        Ray ray = new Ray(_controller.position, _controller.forward);

        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            if (_menu.gameObject.activeSelf) HideMenu();
            else ShowMenu(ray);
        }

        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch) &&
            !_menu.gameObject.activeSelf)
        {
            PinSelected();
        }

        bool menuVisible = _menu.gameObject.activeSelf;
        bool hasHit;
        RaycastHit hit;

        // Menu owns ray interaction while visible. World notes cannot steal focus.
        if (menuVisible)
        {
            hasHit = TryRaycastMenu(ray, out hit);
            if (hasHit || _grabbed == _menu)
                _menuMissTime = 0f;
            else
                _menuMissTime += Time.deltaTime;

            if (_menuMissTime >= MenuMissHideDelay && _grabbed != _menu)
            {
                HideMenu();
                menuVisible = false;
                hasHit = Physics.Raycast(ray, out hit, 10f);
            }
        }
        else
        {
            hasHit = Physics.Raycast(ray, out hit, 10f);
        }

        _rayLine.SetPosition(0, ray.origin);
        _rayLine.SetPosition(1, ray.GetPoint(hasHit ? hit.distance : 2f));
        _hoverOutline.SetTarget(hasHit ? hit.collider : null);

        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) && hasHit)
        {
            if (menuVisible)
            {
                MRMenuButton button = hit.collider.GetComponent<MRMenuButton>();
                if (button != null)
                {
                    button.Invoke();
                    HideMenu();
                }
            }
            else
            {
                MRNote note = hit.collider.GetComponentInParent<MRNote>();
                if (note != null)
                    Select(note);
            }
        }

        if (OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch) && hasHit)
        {
            if (menuVisible)
            {
                BeginGrab(_menu, hit.distance);
            }
            else
            {
                MRNote note = hit.collider.GetComponentInParent<MRNote>();
                if (note != null && FindAnchor(note.transform) == null)
                {
                    Select(note);
                    BeginGrab(note.transform, hit.distance);
                }
            }
        }

        UpdateGrab(ray);
        PollKeyboard();
    }

    public void Select(MRNote note)
    {
        _selected = note;
        Debug.Log(note == null ? "[MR UI] Selection cleared." : $"[MR UI] Selected {note.Kind}.");
    }

    void ShowMenu(Ray controllerRay)
    {
        _menu.gameObject.SetActive(true);
        _menu.position = controllerRay.GetPoint(0.55f);

        Camera camera = Camera.main;
        Vector3 awayFromViewer = camera != null
            ? (_menu.position - camera.transform.position).normalized
            : controllerRay.direction;
        _menu.rotation = Quaternion.LookRotation(awayFromViewer, Vector3.up);
        _menuMissTime = 0f;
    }

    void HideMenu()
    {
        if (_menu != null)
            _menu.gameObject.SetActive(false);
        if (_hoverOutline != null)
            _hoverOutline.SetTarget(null);
        if (_grabbed == _menu)
            _grabbed = null;
    }

    void BuildMenu() ///사이즈 알빠? 알아서 수정
    {
        _menu = new GameObject("MR Tool Bar").transform;
        _menu.SetParent(transform, false);

        GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        panel.name = "Menu Panel";
        panel.transform.SetParent(_menu, false);
        panel.transform.localScale = new Vector3(0.42f, 0.12f, 0.015f);
        MRMaterials.ApplyColor(panel.GetComponent<Renderer>(), new Color(0.025f, 0.035f, 0.055f, 1f));

        CreateMenuButton("Text", -0.13f, StartOrEditText, MenuIcon.Text);
        CreateMenuButton("Photo", 0f, Capture, MenuIcon.Photo);
        CreateMenuButton("Scan", 0.13f, Scan, MenuIcon.Scan);
    }

    void CreateMenuButton(string name, float x, Action action, MenuIcon icon)
    {
        GameObject button = GameObject.CreatePrimitive(PrimitiveType.Cube);
        button.name = $"Menu {name}";
        button.transform.SetParent(_menu, false);
        button.transform.localPosition = new Vector3(x, 0f, -0.018f);
        button.transform.localScale = new Vector3(0.105f, 0.09f, 0.02f);
        MRMaterials.ApplyColor(button.GetComponent<Renderer>(), new Color(0.075f, 0.16f, 0.25f, 1f));
        button.AddComponent<MRMenuButton>().Initialize(action);

        if (icon == MenuIcon.Text)
            CreateMenuText("T", new Vector3(x, 0f, -0.032f), 0.052f);
        else if (icon == MenuIcon.Scan)
            CreateMenuText("SCAN", new Vector3(x, 0f, -0.032f), 0.022f);
        else
            CreatePhotoIcon(new Vector3(x, 0f, -0.033f));
    }

    void CreateMenuText(string value, Vector3 position, float size)
    {
        GameObject textObject = new GameObject($"Icon {value}");
        textObject.transform.SetParent(_menu, false);
        textObject.transform.localPosition = position;
        TextMesh text = textObject.AddComponent<TextMesh>();
        MRFontProvider.Configure(text, value, size, Color.white);
    }

    void CreatePhotoIcon(Vector3 center)
    {
        GameObject iconObject = new GameObject("Icon Photo");
        iconObject.transform.SetParent(_menu, false);
        iconObject.transform.localPosition = center;

        LineRenderer line = iconObject.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.loop = false;
        line.positionCount = 8;
        line.startWidth = 0.004f;
        line.endWidth = 0.004f;
        line.material = MRMaterials.CreateUnlit(Color.white);
        line.SetPositions(new[]
        {
            new Vector3(-0.035f, -0.028f, 0),
            new Vector3(-0.035f,  0.028f, 0),
            new Vector3( 0.035f,  0.028f, 0),
            new Vector3( 0.035f, -0.028f, 0),
            new Vector3(-0.035f, -0.028f, 0),
            new Vector3(-0.012f,  0.002f, 0),
            new Vector3( 0.004f, -0.012f, 0),
            new Vector3( 0.035f,  0.014f, 0)
        });
    }

    void BuildRayAndHover()
    {
        GameObject rayObject = new GameObject("Right Controller Ray");
        _rayLine = rayObject.AddComponent<LineRenderer>();
        _rayLine.positionCount = 2;
        _rayLine.startWidth = 0.003f;
        _rayLine.endWidth = 0.001f;
        _rayLine.useWorldSpace = true;
        _rayLine.material = MRMaterials.CreateUnlit(new Color(0.15f, 0.75f, 1f, 1f));

        GameObject hoverObject = new GameObject("Ray Hover Overlay");
        _hoverOutline = hoverObject.AddComponent<MRHoverOutline>();
    }

    bool TryRaycastMenu(Ray ray, out RaycastHit closestHit)
    {
        closestHit = default;
        float closestDistance = float.MaxValue;
        bool found = false;

        foreach (Collider collider in _menu.GetComponentsInChildren<Collider>())
        {
            if (collider.Raycast(ray, out RaycastHit candidate, 10f) && candidate.distance < closestDistance)
            {
                closestHit = candidate;
                closestDistance = candidate.distance;
                found = true;
            }
        }
        return found;
    }

    void StartOrEditText()
    {
        if (_selected != null && _selected.Kind == MRNote.NoteKind.Text)
        {
            OpenKeyboard(_selected.GetComponentInChildren<TextMesh>());
            return;
        }

        MRNote note = _texts.BeginEdit("");
        Select(note);
        OpenKeyboard(note.GetComponentInChildren<TextMesh>());
    }

    void OpenKeyboard(TextMesh target)
    {
        if (target == null)
            return;

        _keyboardTarget = target;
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
        }
    }

    void Capture() => _capture.CaptureScene();

    void Scan() => _scanner.ToggleScanPreview();

    async void PinSelected()
    {
        if (_selected == null || FindAnchor(_selected.transform) != null)
            return;

        SnapSelectedToWall();
        OVRSpatialAnchor anchor = _selected.Kind == MRNote.NoteKind.Photo
            ? await _photos.AnchorNoteAsync(_selected, $"Photo_{DateTime.Now:HHmmss}")
            : await _texts.AnchorNoteAsync(_selected, $"Text_{DateTime.Now:HHmmss}");
        Debug.Log(anchor != null ? "[MR UI] Note pinned." : "[MR UI] Pin failed.");
    }

    void SnapSelectedToWall()
    {
        if (MRUK.Instance == null || MRUK.Instance.GetCurrentRoom() == null)
            return;

        Ray ray = new Ray(_controller.position, _controller.forward);
        var walls = new LabelFilter(MRUKAnchor.SceneLabels.WALL_FACE |
                                    MRUKAnchor.SceneLabels.INVISIBLE_WALL_FACE |
                                    MRUKAnchor.SceneLabels.INNER_WALL_FACE);
        if (MRUK.Instance.GetCurrentRoom().Raycast(ray, 10f, walls, out RaycastHit hit, out _))
        {
            _selected.transform.position = hit.point + hit.normal * 0.012f;
            // Quad/Text front is local -Z, so +Z points into the wall.
            _selected.transform.rotation = Quaternion.LookRotation(-hit.normal, Vector3.up);
        }
    }

    void UpdateGrab(Ray ray)
    {
        if (_grabbed == null)
            return;

        if (!OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch))
        {
            _grabbed = null;
            return;
        }

        Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
        _grabbed.position = ray.GetPoint(_grabDistance);

        Camera camera = Camera.main;
        if (_grabbed == _menu && camera != null)
        {
            _grabDistance = Mathf.Clamp(_grabDistance + stick.y * Time.deltaTime, 0.25f, 4f);
            _grabbed.position = ray.GetPoint(_grabDistance);
            Vector3 awayFromViewer = (_grabbed.position - camera.transform.position).normalized;
            _grabbed.rotation = Quaternion.LookRotation(awayFromViewer, Vector3.up);
        }
        else
        {
            _grabbed.Rotate(Vector3.up, stick.x * 75f * Time.deltaTime, Space.World);
            float scaleFactor = 1f + stick.y * Time.deltaTime;
            _grabbed.localScale = ClampScale(_grabbed.localScale * scaleFactor);
        }
    }

    void BeginGrab(Transform target, float distance)
    {
        _grabbed = target;
        _grabDistance = distance;
    }

    static OVRSpatialAnchor FindAnchor(Transform target)
    {
        OVRSpatialAnchor anchor = target.GetComponent<OVRSpatialAnchor>();
        if (anchor == null)
            anchor = target.GetComponentInParent<OVRSpatialAnchor>();
        return anchor;
    }

    static Vector3 ClampScale(Vector3 scale)
    {
        float max = Mathf.Max(scale.x, scale.y, scale.z);
        if (max < 0.08f) return scale * (0.08f / max);
        if (max > 2.5f) return scale * (2.5f / max);
        return scale;
    }

    enum MenuIcon
    {
        Text,
        Photo,
        Scan
    }
}

public class MRMenuButton : MonoBehaviour
{
    Action _action;

    public void Initialize(Action action) => _action = action;
    public void Invoke() => _action?.Invoke();
}
