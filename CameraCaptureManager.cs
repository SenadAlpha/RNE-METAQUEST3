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
        CaptureScene(new Rect(0f, 0f, 1f, 1f));
    }

    public void CaptureScene(Rect normalizedCrop)
    {
        if (captureRealCamera && passthroughCamera != null && passthroughCamera.IsPlaying)
        {
            CapturePassthroughCamera(normalizedCrop);
            return;
        }

        StartCoroutine(CaptureVirtualSceneRoutine(normalizedCrop));
    }

    void CapturePassthroughCamera(Rect normalizedCrop)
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

        RectInt crop = GetPixelCrop(normalizedCrop, resolution.x, resolution.y);
        var croppedPixels = new Color32[crop.width * crop.height];
        for (int y = 0; y < crop.height; y++)
        {
            Array.Copy(
                pixels, (crop.y + y) * resolution.x + crop.x,
                croppedPixels, y * crop.width,
                crop.width);
        }

        var texture = new Texture2D(crop.width, crop.height, TextureFormat.RGBA32, false);
        texture.SetPixels32(croppedPixels);
        texture.Apply(false, false);
        CompleteCapture(texture);
    }

    IEnumerator CaptureVirtualSceneRoutine(Rect normalizedCrop)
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

        RectInt crop = GetPixelCrop(normalizedCrop, w, h);
        var tex = new Texture2D(crop.width, crop.height, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(crop.x, crop.y, crop.width, crop.height), 0, 0);
        tex.Apply();

        captureCamera.targetTexture = prevTarget;
        RenderTexture.active = prevActive;
        RenderTexture.ReleaseTemporary(rt);

        CompleteCapture(tex);
    }

    static RectInt GetPixelCrop(Rect normalizedCrop, int width, int height)
    {
        float xMin = Mathf.Clamp01(normalizedCrop.xMin);
        float yMin = Mathf.Clamp01(normalizedCrop.yMin);
        float xMax = Mathf.Clamp01(normalizedCrop.xMax);
        float yMax = Mathf.Clamp01(normalizedCrop.yMax);
        int x = Mathf.Clamp(Mathf.FloorToInt(xMin * width), 0, width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(yMin * height), 0, height - 1);
        int cropWidth = Mathf.Clamp(Mathf.CeilToInt((xMax - xMin) * width), 1, width - x);
        int cropHeight = Mathf.Clamp(Mathf.CeilToInt((yMax - yMin) * height), 1, height - y);
        return new RectInt(x, y, cropWidth, cropHeight);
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
        string path = Path.Combine(dir, $"{fileNamePrefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        return path;
    }
}