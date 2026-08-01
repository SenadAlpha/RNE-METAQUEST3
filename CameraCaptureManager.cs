using System;
using System.Collections;
using System.IO;
using Meta.XR;
using Unity.Collections;
using UnityEngine;

public class CameraCaptureManager : MonoBehaviour
{
    [SerializeField] private Camera captureCamera; // CenterEyeAnchor Camera
    [SerializeField] private PassthroughCameraAccess passthroughCamera;
    [SerializeField] private bool captureRealCamera = true;
    [SerializeField] private string fileNamePrefix = "MR_Capture";
    [SerializeField] private int superSize = 1;

    public event Action<Texture2D, string> OnCaptureComplete;
    public Texture2D LastCapture { get; private set; }

    void Awake()
    {
        if (captureCamera == null) captureCamera = Camera.main;
        if (passthroughCamera == null)
            passthroughCamera = FindFirstObjectByType<PassthroughCameraAccess>();
    }

    public void CaptureScene()
    {
        if (captureRealCamera && passthroughCamera != null && passthroughCamera.IsPlaying)
        {
            CapturePassthroughCamera();
            return;
        }

        StartCoroutine(CaptureVirtualSceneRoutine());
    }

    void CapturePassthroughCamera()
    {
        Vector2Int resolution = passthroughCamera.CurrentResolution;
        NativeArray<Color32> nativeColors = passthroughCamera.GetColors();
        int pixelCount = resolution.x * resolution.y;

        if (!nativeColors.IsCreated || nativeColors.Length < pixelCount)
        {
            Debug.LogError("[CameraCaptureManager] Could not read passthrough camera.");
            return;
        }

        var pixels = new Color32[pixelCount];
        NativeArray<Color32>.Copy(nativeColors, pixels, pixelCount);

        var texture = new Texture2D(resolution.x, resolution.y, TextureFormat.RGBA32, false);
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        CompleteCapture(texture);
    }

    IEnumerator CaptureVirtualSceneRoutine()
    {
        yield return new WaitForEndOfFrame();

        if (captureCamera == null)
        {
            Debug.LogError("[CameraCaptureManager] Capture Camera is not assigned.");
            yield break;
        }

        int w = Screen.width * superSize;
        int h = Screen.height * superSize;
        var rt = RenderTexture.GetTemporary(w, h, 24);

        var prevTarget = captureCamera.targetTexture;
        var prevActive = RenderTexture.active;

        captureCamera.targetTexture = rt;
        captureCamera.Render();
        RenderTexture.active = rt;

        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();

        captureCamera.targetTexture = prevTarget;
        RenderTexture.active = prevActive;
        RenderTexture.ReleaseTemporary(rt);

        CompleteCapture(tex);
    }

    void CompleteCapture(Texture2D tex)
    {
        if (LastCapture != null) Destroy(LastCapture);
        LastCapture = tex;

        string path = SaveToPng(tex);
        OnCaptureComplete?.Invoke(tex, path);
        Debug.Log($"[CameraCaptureManager] Saved: {path}");
    }

    string SaveToPng(Texture2D tex)
    {
        string dir = Path.Combine(Application.persistentDataPath, "Captures");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"{fileNamePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        return path;
    }
}