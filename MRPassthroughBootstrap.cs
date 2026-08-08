using UnityEngine;

/// <summary>
/// Ensures passthrough and center-eye camera are configured on Quest builds.
/// </summary>
public class MRPassthroughBootstrap : MonoBehaviour
{
    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        ConfigurePassthroughCamera();
        ConfigurePassthroughLayer();
#endif
    }

    static void ConfigurePassthroughCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;

        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
    }

    static void ConfigurePassthroughLayer()
    {
        OVRPassthroughLayer layer = FindFirstObjectByType<OVRPassthroughLayer>();
        if (layer == null)
        {
            Debug.LogWarning("[MRPassthroughBootstrap] OVRPassthroughLayer not found.");
            return;
        }

        layer.overlayType = OVROverlay.OverlayType.Underlay;
        layer.hidden = false;
    }
}
