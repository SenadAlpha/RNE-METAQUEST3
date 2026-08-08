using UnityEngine;

public static class MRFontProvider
{
    static Font _font;

    public static Font Font
    {
        get
        {
            if (_font != null)
                return _font;

            _font = Resources.Load<Font>("Fonts/NotoSansKR-VF");
            if (_font != null)
                return _font;

            string[] preferredFonts =
            {
                "Noto Sans CJK KR",
                "Noto Sans KR",
                "Noto Sans",
                "Roboto",
                "sans-serif"
            };

            _font = Font.CreateDynamicFontFromOSFont(preferredFonts, 64);
            if (_font == null)
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return _font;
        }
    }

    public static TextMesh Configure(TextMesh textMesh, string text, float characterSize, Color color)
    {
        textMesh.font = Font;
        textMesh.text = text;
        textMesh.fontSize = 64;
        textMesh.characterSize = characterSize;
        textMesh.anchor = TextAnchor.MiddleCenter;
        textMesh.alignment = TextAlignment.Center;
        textMesh.color = color;

        Refresh(textMesh);
        return textMesh;
    }

    public static void Refresh(TextMesh textMesh)
    {
        if (textMesh == null || textMesh.font == null)
            return;

        textMesh.font.RequestCharactersInTexture(textMesh.text ?? string.Empty, textMesh.fontSize, textMesh.fontStyle);
        var renderer = textMesh.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.sharedMaterial = textMesh.font.material;
    }
}
