using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static class MRUITheme
{
    public static readonly Color Panel = new(0.025f, 0.035f, 0.06f, 0.94f);
    public static readonly Color Surface = new(0.075f, 0.095f, 0.14f, 0.98f);
    public static readonly Color SurfaceHover = new(0.11f, 0.22f, 0.34f, 1f);
    public static readonly Color SurfacePressed = new(0.08f, 0.55f, 0.72f, 1f);
    public static readonly Color SurfaceSelected = new(0.06f, 0.34f, 0.48f, 1f);
    public static readonly Color SurfaceDisabled = new(0.055f, 0.065f, 0.085f, 0.72f);
    public static readonly Color Accent = new(0.15f, 0.86f, 1f, 1f);
    public static readonly Color Text = new(0.94f, 0.97f, 1f, 1f);
    public static readonly Color MutedText = new(0.62f, 0.69f, 0.78f, 1f);
    public static readonly Color Danger = new(0.9f, 0.22f, 0.28f, 1f);
}

public class MRWidget : MonoBehaviour
{
    Renderer _surface;
    Renderer _border;
    TextMesh _label;
    Action _action;
    Action _holdAction;
    Action _releaseAction;
    Color _normal;
    Color _hover;
    Color _pressed;
    Color _targetColor;
    Vector3 _baseScale;
    Vector3 _targetScale;
    bool _hovered;
    bool _selected;
    bool _enabled = true;

    public Collider Collider { get; private set; }
    public string Id { get; private set; }

    public void Initialize(
        string id,
        Renderer surface,
        Renderer border,
        TextMesh label,
        Collider collider,
        Action action,
        Color normal,
        Color hover,
        Color pressed)
    {
        Id = id;
        _surface = surface;
        _border = border;
        _label = label;
        Collider = collider;
        _action = action;
        _normal = normal;
        _hover = hover;
        _pressed = pressed;
        _targetColor = normal;
        _baseScale = transform.localScale;
        _targetScale = _baseScale;
        ApplyVisual(normal, false);
    }

    public void SetHovered(bool hovered)
    {
        if (!_enabled)
            hovered = false;
        if (_hovered == hovered)
            return;

        _hovered = hovered;
        RefreshTarget();
        _targetScale = _baseScale * (hovered ? 1.045f : 1f);
        if (_border != null)
            _border.gameObject.SetActive(hovered || _selected);
    }

    public void SetSelected(bool selected)
    {
        _selected = selected;
        RefreshTarget();
        if (_border != null)
            _border.gameObject.SetActive(_hovered || selected);
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Collider.enabled = enabled;
        RefreshTarget();
        if (_label != null)
            _label.color = enabled ? MRUITheme.Text : MRUITheme.MutedText;
        if (_border != null)
            _border.gameObject.SetActive(enabled && (_hovered || _selected));
    }

    public void Press()
    {
        if (!_enabled)
            return;
        StopAllCoroutines();
        StartCoroutine(PressRoutine());
        _action?.Invoke();
    }

    public void ConfigureHold(Action holdAction, Action releaseAction)
    {
        _holdAction = holdAction;
        _releaseAction = releaseAction;
    }

    public void Hold()
    {
        if (_enabled)
            _holdAction?.Invoke();
    }

    public void Release()
    {
        if (_enabled)
            _releaseAction?.Invoke();
    }

    public void SetLabel(string text)
    {
        if (_label == null)
            return;
        _label.text = text;
        MRFontProvider.Refresh(_label);
    }

    void Update()
    {
        transform.localScale = Vector3.Lerp(transform.localScale, _targetScale, 1f - Mathf.Exp(-18f * Time.deltaTime));
        if (_surface != null)
        {
            Color current = _surface.material.GetColor("_BaseColor");
            ApplyVisual(Color.Lerp(current, _targetColor, 1f - Mathf.Exp(-18f * Time.deltaTime)), false);
        }
    }

    IEnumerator PressRoutine()
    {
        ApplyVisual(_pressed, true);
        _targetScale = _baseScale * 0.96f;
        yield return new WaitForSeconds(0.09f);
        _targetColor = _hovered ? _hover : _normal;
        if (_selected && !_hovered)
            _targetColor = MRUITheme.SurfaceSelected;
        _targetScale = _baseScale * (_hovered ? 1.045f : 1f);
    }

    void RefreshTarget()
    {
        _targetColor = !_enabled
            ? MRUITheme.SurfaceDisabled
            : _hovered
                ? _hover
                : _selected
                    ? MRUITheme.SurfaceSelected
                    : _normal;
    }

    void ApplyVisual(Color color, bool immediate)
    {
        if (_surface != null)
            MRMaterials.SetColor(_surface.material, color);
        if (_border != null)
            MRMaterials.SetColor(_border.material, MRUITheme.Accent);
        if (immediate)
            _targetColor = color;
    }
}

public static class MRWidgetFactory
{
    public static GameObject CreateRoundedPanel(
        Transform parent,
        string name,
        Vector2 size,
        float radius,
        Color color,
        float z = 0f)
    {
        GameObject panel = CreateRoundedVisual(parent, name, size, radius, color, z);
        var box = panel.AddComponent<BoxCollider>();
        box.size = new Vector3(size.x, size.y, 0.012f);
        return panel;
    }

    public static MRWidget CreateButton(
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
        GameObject root = new($"Button_{id}");
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPosition;

        GameObject borderObject = CreateRoundedVisual(
            root.transform, "Hover Border", size + Vector2.one * 0.009f,
            Mathf.Min(size.x, size.y) * 0.28f, MRUITheme.Accent, 0.002f);
        Renderer border = borderObject.GetComponent<Renderer>();
        borderObject.SetActive(false);

        GameObject surfaceObject = CreateRoundedVisual(
            root.transform, "Surface", size,
            Mathf.Min(size.x, size.y) * 0.25f, normal ?? MRUITheme.Surface, 0f);
        Renderer surface = surfaceObject.GetComponent<Renderer>();

        TextMesh text = null;
        if (!string.IsNullOrEmpty(label))
        {
            GameObject labelObject = new("Label");
            labelObject.transform.SetParent(root.transform, false);
            labelObject.transform.localPosition = new Vector3(0f, 0f, -0.008f);
            text = labelObject.AddComponent<TextMesh>();
            MRFontProvider.Configure(text, label, Mathf.Min(0.0075f, size.y * 0.13f), MRUITheme.Text);
        }

        var collider = root.AddComponent<BoxCollider>();
        collider.size = new Vector3(size.x, size.y, 0.025f);

        MRWidget widget = root.AddComponent<MRWidget>();
        widget.Initialize(
            id, surface, border, text, collider, action,
            normal ?? MRUITheme.Surface,
            hover ?? MRUITheme.SurfaceHover,
            pressed ?? MRUITheme.SurfacePressed);
        return widget;
    }

    public static TextMesh CreateLabel(
        Transform parent,
        string name,
        string text,
        Vector3 localPosition,
        float size,
        Color color,
        TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        GameObject labelObject = new(name);
        labelObject.transform.SetParent(parent, false);
        labelObject.transform.localPosition = localPosition;
        TextMesh label = labelObject.AddComponent<TextMesh>();
        MRFontProvider.Configure(label, text, size, color);
        label.anchor = anchor;
        return label;
    }

    static GameObject CreateRoundedVisual(
        Transform parent,
        string name,
        Vector2 size,
        float radius,
        Color color,
        float z)
    {
        GameObject visual = new(name);
        visual.transform.SetParent(parent, false);
        visual.transform.localPosition = new Vector3(0f, 0f, z);

        MeshFilter filter = visual.AddComponent<MeshFilter>();
        filter.sharedMesh = BuildRoundedRectMesh(size.x, size.y, radius, 7);

        MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
        renderer.material = MRMaterials.CreateUnlit(color);
        return visual;
    }

    static Mesh BuildRoundedRectMesh(float width, float height, float radius, int segmentsPerCorner)
    {
        radius = Mathf.Clamp(radius, 0f, Mathf.Min(width, height) * 0.5f);
        var vertices = new List<Vector3> { Vector3.zero };
        var triangles = new List<int>();

        Vector2[] centers =
        {
            new(width * 0.5f - radius, height * 0.5f - radius),
            new(-width * 0.5f + radius, height * 0.5f - radius),
            new(-width * 0.5f + radius, -height * 0.5f + radius),
            new(width * 0.5f - radius, -height * 0.5f + radius)
        };
        float[] starts = { 0f, 90f, 180f, 270f };

        for (int corner = 0; corner < 4; corner++)
        {
            for (int segment = 0; segment <= segmentsPerCorner; segment++)
            {
                float angle = (starts[corner] + segment * 90f / segmentsPerCorner) * Mathf.Deg2Rad;
                Vector2 point = centers[corner] + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                vertices.Add(new Vector3(point.x, point.y, 0f));
            }
        }

        int ringCount = vertices.Count - 1;
        for (int i = 0; i < ringCount; i++)
        {
            triangles.Add(0);
            triangles.Add(1 + i);
            triangles.Add(1 + (i + 1) % ringCount);
        }

        var mesh = new Mesh { name = "RoundedRect" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
