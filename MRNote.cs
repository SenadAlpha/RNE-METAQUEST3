using System;
using TMPro;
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
    }

    public NoteKind Kind { get; private set; }
    public string ImagePath { get; private set; }
    public TextEditorManager TextEditor { get; private set; }
    public TextMeshPro TextComponent { get; private set; }
    public bool IsAnchored => TryGetComponent<OVRSpatialAnchor>(out var anchor) && anchor.Created;

    public void InitializePhoto(string imagePath)
    {
        Kind = NoteKind.Photo;
        ImagePath = imagePath ?? string.Empty;
    }

    public void InitializeText(TextEditorManager editor, TextMeshPro textComponent = null)
    {
        Kind = NoteKind.Text;
        TextEditor = editor;
        TextComponent = textComponent != null ? textComponent : GetComponentInChildren<TextMeshPro>();
    }

    public string BuildPayload()
    {
        var payload = new NotePayload
        {
            kind = Kind.ToString(),
            imagePath = ImagePath,
            scaleX = transform.localScale.x,
            scaleY = transform.localScale.y,
            scaleZ = transform.localScale.z
        };

        if (Kind == NoteKind.Text && TextComponent != null)
        {
            payload.text = TextComponent.text;
            payload.fontSize = TextComponent.fontSize;
            payload.characterSpacing = TextComponent.characterSpacing;
            payload.colorHtml = ColorUtility.ToHtmlStringRGBA(TextComponent.color);
            payload.fontName = TextComponent.font != null ? TextComponent.font.name : string.Empty;
            payload.fontStyle = (int)TextComponent.fontStyle;
        }

        return JsonUtility.ToJson(payload);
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
