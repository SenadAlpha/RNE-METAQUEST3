using System;
using UnityEngine;

public class MRNote : MonoBehaviour
{
    public enum NoteKind
    {
        Photo,
        Text
    }

    [Serializable]
    public class NotePayload
    {
        public string kind;
        public string imagePath;
        public string text;
        public string colorHtml;
        public string fontName;
        public float fontSize;
        public float characterSpacing;
        public int fontStyle;
        public float scaleX;
        public float scaleY;
        public float scaleZ;
        public float backgroundAlpha;
        public bool rotationEnabled;
    }

    public NoteKind Kind { get; private set; }
    public string ImagePath { get; private set; }
    public TextEditorManager TextEditor { get; private set; }
    public TextMesh TextComponent { get; private set; }
    public Renderer BackgroundRenderer { get; private set; }
    public bool RotationEnabled { get; private set; }
    public float BackgroundAlpha { get; private set; } = 0.92f;
    Color _interactionBackgroundColor;
    Color _interactionTextColor;
    bool _interactionFaded;
    public bool IsAnchored
    {
        get
        {
            OVRSpatialAnchor anchor = GetComponentInParent<OVRSpatialAnchor>();
            return anchor != null && anchor.Created;
        }
    }

    public void InitializePhoto(string imagePath)
    {
        Kind = NoteKind.Photo;
        ImagePath = imagePath ?? string.Empty;
        BackgroundRenderer = GetComponentInChildren<Renderer>();
        RotationEnabled = false;
        BackgroundAlpha = 1f;
    }

    public void InitializeText(
        TextEditorManager editor,
        TextMesh textComponent = null,
        Renderer backgroundRenderer = null)
    {
        Kind = NoteKind.Text;
        TextEditor = editor;
        TextComponent = textComponent != null ? textComponent : GetComponentInChildren<TextMesh>();
        BackgroundRenderer = backgroundRenderer != null
            ? backgroundRenderer
            : FindBackgroundRenderer();
        RotationEnabled = false;
        ApplyBackgroundAlpha(BackgroundAlpha);
    }

    public void SetRotationEnabled(bool enabled)
    {
        RotationEnabled = enabled;
    }

    public void ApplyBackgroundAlpha(float alpha)
    {
        BackgroundAlpha = Mathf.Clamp(alpha, 0.08f, 1f);
        if (BackgroundRenderer == null || BackgroundRenderer.material == null)
            return;

        Color color = BackgroundRenderer.material.HasProperty("_BaseColor")
            ? BackgroundRenderer.material.GetColor("_BaseColor")
            : BackgroundRenderer.material.color;
        color.a = BackgroundAlpha;
        MRMaterials.SetColor(BackgroundRenderer.material, color);
    }

    public void SetInteractionOpacity(float opacity)
    {
        opacity = Mathf.Clamp01(opacity);
        if (!_interactionFaded)
        {
            if (BackgroundRenderer != null)
                _interactionBackgroundColor = ReadRendererColor(BackgroundRenderer);
            if (TextComponent != null)
                _interactionTextColor = TextComponent.color;
            _interactionFaded = true;
        }

        if (BackgroundRenderer != null)
        {
            Color color = _interactionBackgroundColor;
            color.a *= opacity;
            MRMaterials.SetColor(BackgroundRenderer.material, color);
        }
        if (TextComponent != null)
        {
            Color color = _interactionTextColor;
            color.a *= opacity;
            TextComponent.color = color;
        }
    }

    public void RestoreInteractionOpacity()
    {
        if (!_interactionFaded)
            return;
        if (BackgroundRenderer != null)
            MRMaterials.SetColor(BackgroundRenderer.material, _interactionBackgroundColor);
        if (TextComponent != null)
            TextComponent.color = _interactionTextColor;
        _interactionFaded = false;
    }

    public string BuildPayload()
    {
        var payload = new NotePayload
        {
            kind = Kind.ToString(),
            imagePath = ImagePath,
            scaleX = transform.localScale.x,
            scaleY = transform.localScale.y,
            scaleZ = transform.localScale.z,
            backgroundAlpha = BackgroundAlpha,
            rotationEnabled = RotationEnabled
        };

        if (Kind == NoteKind.Text && TextComponent != null)
        {
            payload.text = TextComponent.text;
            payload.fontSize = TextComponent.characterSize;
            payload.characterSpacing = 0f;
            payload.colorHtml = ColorUtility.ToHtmlStringRGBA(TextComponent.color);
            payload.fontName = TextComponent.font != null ? TextComponent.font.name : string.Empty;
            payload.fontStyle = (int)TextComponent.fontStyle;
        }

        return JsonUtility.ToJson(payload);
    }

    public void RestoreVisualSettings(NotePayload payload)
    {
        if (payload == null)
            return;
        RotationEnabled = payload.rotationEnabled;
        ApplyBackgroundAlpha(payload.backgroundAlpha > 0f ? payload.backgroundAlpha : BackgroundAlpha);
    }

    Renderer FindBackgroundRenderer()
    {
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (renderer.GetComponent<TextMesh>() == null)
                return renderer;
        }
        return null;
    }

    static Color ReadRendererColor(Renderer renderer)
    {
        return renderer.material.HasProperty("_BaseColor")
            ? renderer.material.GetColor("_BaseColor")
            : renderer.material.color;
    }

    public static Vector3 ReadScale(NotePayload payload, Vector3 fallback)
    {
        if (payload == null || payload.scaleX <= 0 || payload.scaleY <= 0 || payload.scaleZ <= 0)
        {
            return fallback;
        }

        return new Vector3(payload.scaleX, payload.scaleY, payload.scaleZ);
    }
}
