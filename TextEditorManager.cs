using System;
using System.Threading.Tasks;
using UnityEngine;

public class TextEditorManager : MonoBehaviour
{
    [SerializeField] private GameObject textPrefab;
    [SerializeField] private SpatialAnchorManager anchorManager;

    [Header("Defaults")]
    [SerializeField] private float defaultCharacterSize = 0.04f;
    [SerializeField] private Color defaultColor = Color.white;

    GameObject _editTarget;
    TextMesh _text;
    int _colorIndex;
    readonly Color[] _colors =
    {
        Color.white,
        new Color(1f, 0.85f, 0.2f),
        new Color(0.25f, 0.8f, 1f),
        new Color(1f, 0.35f, 0.4f),
        new Color(0.45f, 1f, 0.55f)
    };

    public GameObject CurrentTarget => _editTarget;
    public TextMesh CurrentText => _text;
    public event Action<MRNote> OnTextCreated;

    void Awake()
    {
        if (anchorManager == null)
            anchorManager = GetComponent<SpatialAnchorManager>();
    }

    public MRNote BeginEdit(string initialText = "New Text")
    {
        _editTarget = CreateTextObject();
        _text = _editTarget.GetComponentInChildren<TextMesh>();

        MRFontProvider.Configure(
            _text,
            string.IsNullOrEmpty(initialText) ? "새 메모" : initialText,
            defaultCharacterSize,
            defaultColor);
        PlaceInFrontOfUser(_editTarget.transform);
        var note = _editTarget.GetComponent<MRNote>();
        note.InitializeText(this, _text, FindBackgroundRenderer(_editTarget));
        OnTextCreated?.Invoke(note);
        return note;
    }

    public void SetText(string value)
    {
        if (!_text) return;
        _text.text = value;
        MRFontProvider.Refresh(_text);
    }
    public void SetFontSize(float size) { if (_text) _text.characterSize = size; }
    public void SetColor(Color c) { if (_text) _text.color = c; }
    public void SetFont(Font font) { if (_text && font != null) _text.font = font; }

    public Color CycleColor()
    {
        _colorIndex = (_colorIndex + 1) % _colors.Length;
        SetColor(_colors[_colorIndex]);
        return _colors[_colorIndex];
    }

    public FontStyle CycleFontStyle()
    {
        if (_text == null)
            return FontStyle.Normal;

        _text.fontStyle = _text.fontStyle switch
        {
            FontStyle.Normal => FontStyle.Bold,
            FontStyle.Bold => FontStyle.Italic,
            _ => FontStyle.Normal
        };
        return _text.fontStyle;
    }

    public void Move(Vector3 delta) { if (_editTarget) _editTarget.transform.position += delta; }
    public void RotateY(float degrees) { if (_editTarget) _editTarget.transform.Rotate(0, degrees, 0); }

    public async Task CommitAnchorAsync(string label)
    {
        if (_editTarget == null) return;

        await anchorManager.CreateAnchorAsync(
            _editTarget,
            label,
            "Text",
            _editTarget.GetComponent<MRNote>().BuildPayload());

        _editTarget = null;
        _text = null;
    }

    public async Task<OVRSpatialAnchor> AnchorNoteAsync(MRNote note, string label)
    {
        if (note == null || anchorManager == null)
            return null;

        var anchor = await anchorManager.CreateAnchorAsync(
            note.gameObject, label, "Text", note.BuildPayload());
        if (anchor != null && note.gameObject == _editTarget)
        {
            _editTarget = null;
            _text = null;
        }
        return anchor;
    }

    public MRNote RestoreText(Transform anchorTransform, string payloadJson)
    {
        var payload = JsonUtility.FromJson<MRNote.NotePayload>(payloadJson);
        if (payload == null)
            return null;

        GameObject root = CreateTextObject();
        root.name = "RestoredText";
        root.transform.SetParent(anchorTransform, false);
        root.transform.localScale = MRNote.ReadScale(payload, root.transform.localScale);

        var text = root.GetComponentInChildren<TextMesh>();
        MRFontProvider.Configure(
            text,
            payload.text,
            payload.fontSize > 0 ? payload.fontSize : defaultCharacterSize,
            defaultColor);
        text.fontStyle = (FontStyle)payload.fontStyle;

        if (!string.IsNullOrEmpty(payload.fontName))
        {
            foreach (Font font in Resources.LoadAll<Font>("Fonts"))
            {
                if (font.name == payload.fontName)
                {
                    text.font = font;
                    break;
                }
            }
        }

        if (ColorUtility.TryParseHtmlString($"#{payload.colorHtml}", out Color color))
            text.color = color;
        MRFontProvider.Refresh(text);

        var note = root.GetComponent<MRNote>();
        note.InitializeText(this, text, FindBackgroundRenderer(root));
        note.RestoreVisualSettings(payload);
        OnTextCreated?.Invoke(note);
        return note;
    }

    void PlaceInFrontOfUser(Transform t)
    {
        var cam = Camera.main.transform;
        t.position = cam.position + cam.forward * 0.6f;
        // TextMesh front side faces local -Z. Keep local +Z pointing away from viewer.
        t.rotation = Quaternion.LookRotation(cam.forward, Vector3.up);
    }

    GameObject CreateTextObject()
    {
        GameObject root;
        TextMesh text;

        if (textPrefab != null)
        {
            root = Instantiate(textPrefab);
            text = root.GetComponentInChildren<TextMesh>();
        }
        else
        {
            root = new GameObject("TextNote");

            var background = GameObject.CreatePrimitive(PrimitiveType.Quad);
            background.name = "Background";
            background.transform.SetParent(root.transform, false);
            background.transform.localScale = new Vector3(0.65f, 0.24f, 1f);
            var renderer = background.GetComponent<Renderer>();
            renderer.material = MRMaterials.CreateUnlit(new Color(0.04f, 0.05f, 0.07f, 0.92f));

            var textObject = new GameObject("Text");
            textObject.transform.SetParent(root.transform, false);
            textObject.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            text = textObject.AddComponent<TextMesh>();
            MRFontProvider.Configure(text, "새 메모", defaultCharacterSize, defaultColor);
        }

        if (text == null)
            text = root.AddComponent<TextMesh>();

        if (root.GetComponent<Collider>() == null)
        {
            var collider = root.AddComponent<BoxCollider>();
            collider.size = new Vector3(0.65f, 0.24f, 0.02f);
        }

        if (root.GetComponent<MRNote>() == null)
            root.AddComponent<MRNote>();

        return root;
    }

    static Renderer FindBackgroundRenderer(GameObject root)
    {
        Transform background = root.transform.Find("Background");
        return background != null ? background.GetComponent<Renderer>() : null;
    }
}
