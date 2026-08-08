using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Loads URP Unlit materials from Resources so shaders are included in Android builds.
/// </summary>
public static class MRMaterials
{
    static Material _baseUnlit;

    public static Material CreateUnlit(Color color)
    {
        EnsureBaseLoaded();
        if (_baseUnlit == null)
        {
            Debug.LogError("[MRMaterials] Missing Resources/MR/MRUnlit.mat");
            return null;
        }

        var material = new Material(_baseUnlit);
        ApplyColor(material, color);
        ConfigureSurface(material, color.a < 0.999f);
        if (material.HasProperty("_Cull"))
            material.SetFloat("_Cull", (float)CullMode.Off);
        return material;
    }

    public static void ApplyColor(Renderer renderer, Color color)
    {
        if (renderer == null)
            return;

        Material material = CreateUnlit(color);
        if (material != null)
            renderer.material = material;
    }

    static void EnsureBaseLoaded()
    {
        if (_baseUnlit != null)
            return;
        _baseUnlit = Resources.Load<Material>("MR/MRUnlit");
    }

    static void ApplyColor(Material material, Color color)
    {
        material.color = color;
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
    }

    public static void SetColor(Material material, Color color)
    {
        if (material == null)
            return;
        ApplyColor(material, color);
        ConfigureSurface(material, color.a < 0.999f);
    }

    static void ConfigureSurface(Material material, bool transparent)
    {
        if (!material.HasProperty("_Surface"))
            return;

        material.SetFloat("_Surface", transparent ? 1f : 0f);
        material.SetFloat("_ZWrite", transparent ? 0f : 1f);
        material.SetFloat("_SrcBlend", transparent ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
        material.SetFloat("_DstBlend", transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
        material.renderQueue = transparent ? (int)RenderQueue.Transparent : (int)RenderQueue.Geometry;

        if (transparent)
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        else
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
    }
}
