using System;
using System.Threading.Tasks;
using Meta.XR.MRUtilityKit;
using TMPro;
using UnityEngine;

public class MRProductivityUI : MonoBehaviour
{
    CameraCaptureManager _capture;
    DocumentScanner _scanner;
    SpatialAnchorManager _anchors;
    PhotoAnchorController _photos;
    TextEditorManager _texts;
    Transform _controller;
    Transform _menu;
    TextMeshPro _status;
    LineRenderer _rayLine;
    MRNote _selected;
    Transform _grabbed;
    float _grabDistance;
    TouchScreenKeyboard _keyboard;
    TextMeshPro _keyboardTarget;
    int _colorIndex;
    int _fontIndex;
    int _spacingIndex;

    readonly Color[] _noteColors =
    {
        Color.white,
        new Color(1f, 0.85f, 0.2f),
        new Color(0.25f, 0.8f, 1f),
        new Color(1f, 0.35f, 0.4f),
        new Color(0.45f, 1f, 0.55f)
    };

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
        BuildRay();
        _photos.OnPhotoCreated += Select;
        _texts.OnTextCreated += Select;
        SetStatus("Ready");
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
        bool hitSomething = Physics.Raycast(ray, out RaycastHit hit, 10f);
        UpdateRay(ray, hitSomething ? hit.distance : 2f);

        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) && hitSomething)
        {
            var button = hit.collider.GetComponentInParent<MRMenuButton>();
            if (button != null)
            {
                button.Invoke();
            }
            else
            {
                var note = hit.collider.GetComponentInParent<MRNote>();
                if (note != null)
                    Select(note);
            }
        }

        if (OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch) && hitSomething)
        {
            MRNote note = hit.collider.GetComponentInParent<MRNote>();
            if (note != null)
            {
                if (FindAnchor(note.transform) != null)
                {
                    SetStatus("Pinned note. Delete and recreate to move.");
                }
                else
                {
                    Select(note);
                    BeginGrab(note.transform, hit.distance);
                }
            }
            else if (hit.collider.transform.IsChildOf(_menu))
            {
                BeginGrab(_menu, hit.distance);
            }
        }

        if (_grabbed != null && OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch))
        {
            Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
            if (_grabbed == _menu)
                _grabDistance = Mathf.Clamp(_grabDistance + stick.y * Time.deltaTime, 0.25f, 4f);
            _grabbed.position = ray.GetPoint(_grabDistance);
            _grabbed.Rotate(Vector3.up, stick.x * 75f * Time.deltaTime, Space.World);

            if (_grabbed != _menu && Mathf.Abs(stick.y) > 0.15f)
            {
                float factor = 1f + stick.y * Time.deltaTime;
                _grabbed.localScale = ClampScale(_grabbed.localScale * factor);
            }
        }

        if (OVRInput.GetUp(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch))
            _grabbed = null;

        PollKeyboard();
    }

    public void Select(MRNote note)
    {
        _selected = note;
        SetStatus(note == null ? "No selection" : $"Selected: {note.Kind}");
    }

    void BuildMenu()
    {
        _menu = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        _menu.name = "MR Productivity Menu";
        _menu.SetParent(transform, false);
        _menu.localScale = new Vector3(0.72f, 0.42f, 0.025f);

        Camera cam = Camera.main;
        if (cam != null)
        {
            _menu.position = cam.transform.position + cam.transform.forward * 0.75f - cam.transform.up * 0.08f;
            _menu.rotation = Quaternion.LookRotation(-cam.transform.forward, Vector3.up);
        }

        var panelRenderer = _menu.GetComponent<Renderer>();
        panelRenderer.material = CreateColorMaterial(new Color(0.025f, 0.035f, 0.055f, 0.96f));

        Transform content = new GameObject("Content").transform;
        content.SetParent(_menu, false);
        content.localScale = new Vector3(1f / _menu.localScale.x, 1f / _menu.localScale.y, 1f / _menu.localScale.z);

        CreateLabel(content, "MR NOTES", new Vector3(0, 0.16f, 0.018f), 3.3f, new Vector2(0.65f, 0.06f));
        _status = CreateLabel(content, "", new Vector3(0, -0.17f, 0.018f), 1.8f, new Vector2(0.65f, 0.05f));

        AddButton(content, "TEXT", -0.23f, 0.08f, StartText);
        AddButton(content, "CAMERA", 0f, 0.08f, Capture);
        AddButton(content, "SCAN", 0.23f, 0.08f, Scan);
        AddButton(content, "COLOR", -0.23f, 0f, ChangeColor);
        AddButton(content, "FONT", 0f, 0f, ChangeFont);
        AddButton(content, "PIN WALL", 0.23f, 0f, PinSelected);
        AddButton(content, "DELETE", -0.23f, -0.08f, DeleteSelected);
        AddButton(content, "EDIT", 0f, -0.08f, EditSelectedText);
        AddButton(content, "SPACING", 0.23f, -0.08f, ChangeSpacing);
    }

    void AddButton(Transform parent, string label, float x, float y, Action action)
    {
        GameObject button = GameObject.CreatePrimitive(PrimitiveType.Cube);
        button.name = $"Button_{label}";
        button.transform.SetParent(parent, false);
        button.transform.localPosition = new Vector3(x, y, 0.035f);
        button.transform.localScale = new Vector3(0.2f, 0.058f, 0.025f);
        button.GetComponent<Renderer>().material = CreateColorMaterial(new Color(0.08f, 0.22f, 0.35f, 1f));
        button.AddComponent<MRMenuButton>().Initialize(action);
        CreateLabel(button.transform, label, new Vector3(0, 0, 0.53f), 2.1f, new Vector2(0.18f, 0.05f));
    }

    TextMeshPro CreateLabel(Transform parent, string text, Vector3 position, float fontSize, Vector2 size)
    {
        var go = new GameObject($"Label_{text}");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.rectTransform.sizeDelta = size * 100f;
        go.transform.localScale = Vector3.one * 0.01f;
        return tmp;
    }

    void BuildRay()
    {
        var go = new GameObject("Right Controller Ray");
        _rayLine = go.AddComponent<LineRenderer>();
        _rayLine.positionCount = 2;
        _rayLine.startWidth = 0.003f;
        _rayLine.endWidth = 0.001f;
        _rayLine.useWorldSpace = true;
        _rayLine.material = CreateColorMaterial(new Color(0.15f, 0.75f, 1f, 1f));
    }

    void UpdateRay(Ray ray, float distance)
    {
        _rayLine.SetPosition(0, ray.origin);
        _rayLine.SetPosition(1, ray.GetPoint(distance));
    }

    void StartText()
    {
        MRNote note = _texts.BeginEdit("");
        Select(note);
        OpenKeyboard(note.GetComponentInChildren<TextMeshPro>());
    }

    void EditSelectedText()
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            SetStatus("Select a text note first.");
            return;
        }
        OpenKeyboard(_selected.GetComponentInChildren<TextMeshPro>());
    }

    void OpenKeyboard(TextMeshPro target)
    {
        _keyboardTarget = target;
        _keyboard = TouchScreenKeyboard.Open(
            target != null ? target.text : string.Empty,
            TouchScreenKeyboardType.Default,
            false, true, false, false,
            "Enter note");
        SetStatus("Keyboard opened.");
    }

    void PollKeyboard()
    {
        if (_keyboard == null || _keyboardTarget == null)
            return;

        _keyboardTarget.text = _keyboard.text;
        if (_keyboard.status != TouchScreenKeyboard.Status.Visible)
        {
            SetStatus("Text updated.");
            _keyboard = null;
            _keyboardTarget = null;
        }
    }

    void Capture()
    {
        SetStatus("Capturing...");
        _capture.CaptureScene();
    }

    void Scan()
    {
        bool wasPreviewing = _scanner.IsPreviewing;
        _scanner.ToggleScanPreview();
        SetStatus(wasPreviewing
            ? "Scanning document..."
            : "Scan preview. Aim at paper, then press SCAN again.");
    }

    void ChangeColor()
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            SetStatus("Select a text note first.");
            return;
        }

        _colorIndex = (_colorIndex + 1) % _noteColors.Length;
        _selected.GetComponentInChildren<TextMeshPro>().color = _noteColors[_colorIndex];
        SetStatus("Text color changed.");
    }

    void ChangeFont()
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            SetStatus("Select a text note first.");
            return;
        }

        TextMeshPro text = _selected.GetComponentInChildren<TextMeshPro>();
        TMP_FontAsset[] fonts = Resources.LoadAll<TMP_FontAsset>("Fonts");
        if (fonts.Length == 0)
        {
            text.fontStyle = text.fontStyle == FontStyles.Normal ? FontStyles.Bold :
                text.fontStyle == FontStyles.Bold ? FontStyles.Italic : FontStyles.Normal;
            SetStatus($"No Fonts resources. Style: {text.fontStyle}");
            return;
        }

        _fontIndex = (_fontIndex + 1) % fonts.Length;
        text.font = fonts[_fontIndex];
        SetStatus($"Font: {text.font.name}");
    }

    void ChangeSpacing()
    {
        if (_selected == null || _selected.Kind != MRNote.NoteKind.Text)
        {
            SetStatus("Select a text note first.");
            return;
        }

        float[] spacings = { 0f, 5f, 10f, -3f };
        _spacingIndex = (_spacingIndex + 1) % spacings.Length;
        TextMeshPro text = _selected.GetComponentInChildren<TextMeshPro>();
        text.characterSpacing = spacings[_spacingIndex];
        SetStatus($"Spacing: {text.characterSpacing}");
    }

    async void PinSelected()
    {
        if (_selected == null)
        {
            SetStatus("Select a note first.");
            return;
        }
        if (FindAnchor(_selected.transform) != null)
        {
            SetStatus("Already pinned.");
            return;
        }

        SnapSelectedToWall();
        SetStatus("Saving spatial anchor...");
        OVRSpatialAnchor anchor = _selected.Kind == MRNote.NoteKind.Photo
            ? await _photos.AnchorNoteAsync(_selected, $"Photo_{DateTime.Now:HHmmss}")
            : await _texts.AnchorNoteAsync(_selected, $"Text_{DateTime.Now:HHmmss}");
        SetStatus(anchor != null ? "Pinned and saved." : "Pin failed.");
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
            _selected.transform.rotation = Quaternion.LookRotation(hit.normal, Vector3.up);
        }
    }

    async void DeleteSelected()
    {
        if (_selected == null)
            return;

        Transform target = _selected.transform;
        OVRSpatialAnchor anchor = FindAnchor(target);
        if (anchor != null)
        {
            SetStatus("Removing anchor...");
            if (!await _anchors.RemoveAnchorAsync(anchor))
                return;
            target = anchor.transform;
        }

        Destroy(target.gameObject);
        _selected = null;
        SetStatus("Deleted.");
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

    Material CreateColorMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        var material = new Material(shader);
        material.color = color;
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        return material;
    }

    void SetStatus(string message)
    {
        if (_status != null)
            _status.text = message;
        Debug.Log($"[MRProductivityUI] {message}");
    }
}

public class MRMenuButton : MonoBehaviour
{
    Action _action;

    public void Initialize(Action action) => _action = action;
    public void Invoke() => _action?.Invoke();
}
