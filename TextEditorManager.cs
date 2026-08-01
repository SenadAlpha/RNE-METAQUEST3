using System;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;

public class TextEditorManager : MonoBehaviour
{
    [SerializeField] private GameObject textPrefab; // 3D TextMeshPro
    [SerializeField] private SpatialAnchorManager anchorManager;

    [Header("Defaults")]
    [SerializeField] private float defaultFontSize = 5f;
    [SerializeField] private Color defaultColor = Color.white;

    GameObject _editTarget;
    TextMeshPro _tmp;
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
    public TextMeshPro CurrentText => _tmp;
    public event Action<MRNote> OnTextCreated;

    void Awake()
    {
        if (anchorManager == null)
            anchorManager = GetComponent<SpatialAnchorManager>();
    }

    public MRNote BeginEdit(string initialText = "New Text")
    {
        if (_editTarget == null)
        {
            _editTarget = CreateTextObject();
            _tmp = _editTarget.GetComponentInChildren<TextMeshPro>();
        }

        _tmp.text = initialText;
        _tmp.fontSize = defaultFontSize;
        _tmp.color = defaultColor;
        PlaceInFrontOfUser(_editTarget.transform);
        var note = _editTarget.GetComponent<MRNote>();
        note.InitializeText(this, _tmp);
        OnTextCreated?.Invoke(note);
        return note;
    }

    public void SetText(string value) { if (_tmp) _tmp.text = value; }
    public void SetFontSize(float size) { if (_tmp) _tmp.fontSize = size; }
    public void SetCharacterSpacing(float spacing) { if (_tmp) _tmp.characterSpacing = spacing; }
    public void SetColor(Color c) { if (_tmp) _tmp.color = c; }
    public void SetFont(TMP_FontAsset font) { if (_tmp) _tmp.font = font; }

    public Color CycleColor()
    {
        _colorIndex = (_colorIndex + 1) % _colors.Length;
        SetColor(_colors[_colorIndex]);
        return _colors[_colorIndex];
    }

    public FontStyles CycleFontStyle()
    {
        if (_tmp == null)
            return FontStyles.Normal;
        _tmp.fontStyle = _tmp.fontStyle == FontStyles.Normal ? FontStyles.Bold :
            _tmp.fontStyle == FontStyles.Bold ? FontStyles.Italic : FontStyles.Normal;
        return _tmp.fontStyle;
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
        _tmp = null;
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
            _tmp = null;
        }
        return anchor;
    }

    public void FillPayload(MRNote.NotePayload payload)
    {
        if (_tmp == null || payload == null)
            return;

        payload.text = _tmp.text;
        payload.fontSize = _tmp.fontSize;
        payload.characterSpacing = _tmp.characterSpacing;
        payload.colorHtml = ColorUtility.ToHtmlStringRGBA(_tmp.color);
        payload.fontStyle = (int)_tmp.fontStyle;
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

        var text = root.GetComponentInChildren<TextMeshPro>();
        text.text = payload.text;
        text.fontSize = payload.fontSize > 0 ? payload.fontSize : defaultFontSize;
        text.characterSpacing = payload.characterSpacing;
        text.fontStyle = (FontStyles)payload.fontStyle;
        if (!string.IsNullOrEmpty(payload.fontName))
        {
            foreach (TMP_FontAsset font in Resources.LoadAll<TMP_FontAsset>("Fonts"))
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

        var note = root.GetComponent<MRNote>();
        note.InitializeText(this, text);
        OnTextCreated?.Invoke(note);
        return note;
    }

    void PlaceInFrontOfUser(Transform t)
    {
        var cam = Camera.main.transform;
        t.position = cam.position + cam.forward * 0.6f;
        t.rotation = Quaternion.LookRotation(-cam.forward);
    }

    GameObject CreateTextObject()
    {
        GameObject root;
        TextMeshPro text;

        if (textPrefab != null)
        {
            root = Instantiate(textPrefab);
            text = root.GetComponentInChildren<TextMeshPro>();
        }
        else
        {
            root = new GameObject("TextNote");
            var textObject = new GameObject("Text");
            textObject.transform.SetParent(root.transform, false);
            text = textObject.AddComponent<TextMeshPro>();
            text.rectTransform.sizeDelta = new Vector2(60f, 20f);
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = true;
            textObject.transform.localScale = Vector3.one * 0.01f;
            textObject.transform.localPosition = new Vector3(0, 0, -0.002f);

            var background = GameObject.CreatePrimitive(PrimitiveType.Quad);
            background.name = "Background";
            background.transform.SetParent(root.transform, false);
            background.transform.localScale = new Vector3(0.65f, 0.24f, 1f);
            var renderer = background.GetComponent<Renderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            renderer.material = new Material(shader);
            renderer.material.color = new Color(0.04f, 0.05f, 0.07f, 0.92f);
            if (renderer.material.HasProperty("_BaseColor"))
                renderer.material.SetColor("_BaseColor", new Color(0.04f, 0.05f, 0.07f, 0.92f));
        }

        if (text == null)
            text = root.AddComponent<TextMeshPro>();
        if (root.GetComponent<Collider>() == null)
        {
            var collider = root.AddComponent<BoxCollider>();
            collider.size = new Vector3(0.65f, 0.24f, 0.02f);
        }
        if (root.GetComponent<MRNote>() == null)
            root.AddComponent<MRNote>();
        return root;
    }
}