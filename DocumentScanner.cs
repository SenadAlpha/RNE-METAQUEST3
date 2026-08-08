using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Meta.XR;
using Unity.Collections;
using UnityEngine;

/// <summary>
/// OpenCV 없이 MRUK Passthrough Camera 프레임에서 문서 윤곽을 찾아 원근 보정한다.
/// 스캔 버튼을 눌렀을 때만 CPU 처리를 수행한다.
/// </summary>
public class DocumentScanner : MonoBehaviour
{
    [Header("Camera Source")]
    [SerializeField] private PassthroughCameraAccess cameraAccess;

    [Header("Detection")]
    [SerializeField, Range(120, 640)] private int detectionWidth = 320;
    [SerializeField, Range(20, 200)] private int edgeThreshold = 70;
    [SerializeField, Range(0.03f, 0.8f)] private float minimumDocumentArea = 0.06f;
    [SerializeField, Range(0, 4)] private int edgeDilations = 2;

    [Header("Output")]
    [SerializeField, Range(256, 2048)] private int maximumOutputSize = 1536;

    public event Action<Texture2D, string> OnScanComplete;
    public event Action<bool> OnDocumentDetectionChanged;
    public Texture2D LastScan { get; private set; }
    public bool IsPreviewing { get; private set; }
    public bool HasDetectedDocument { get; private set; }

    LineRenderer _documentOutline;
    Coroutine _previewRoutine;
    Vector2[] _smoothedCorners;
    int _stableDetectionFrames;
    int _missedDetectionFrames;

    public void ToggleScanPreview()
    {
        if (IsPreviewing)
        {
            ScanDocument();
            StopPreview();
        }
        else
        {
            StartPreview();
        }
    }

    public void StartPreview()
    {
        if (IsPreviewing)
            return;

        IsPreviewing = true;
        EnsureOutline();
        _documentOutline.enabled = true;
        _previewRoutine = StartCoroutine(PreviewRoutine());
    }

    public void StopPreview()
    {
        IsPreviewing = false;
        if (_previewRoutine != null)
            StopCoroutine(_previewRoutine);
        _previewRoutine = null;
        if (_documentOutline != null)
            _documentOutline.enabled = false;
        _smoothedCorners = null;
        _stableDetectionFrames = 0;
        _missedDetectionFrames = 0;
        SetDocumentDetected(false);
    }

    public bool ScanDocument()
    {
        return ScanDocument(new Rect(0f, 0f, 1f, 1f));
    }

    public bool ScanDocument(Rect normalizedCrop)
    {
        if (cameraAccess == null)
        {
            Debug.LogError("[DocumentScanner] PassthroughCameraAccess is not assigned.");
            return false;
        }

        if (!cameraAccess.IsPlaying)
        {
            Debug.LogWarning("[DocumentScanner] Passthrough camera is not ready.");
            return false;
        }

        Vector2Int resolution = cameraAccess.CurrentResolution;
        NativeArray<Color32> nativeColors = cameraAccess.GetColors();
        if (!nativeColors.IsCreated || nativeColors.Length < resolution.x * resolution.y)
        {
            Debug.LogError("[DocumentScanner] Could not read passthrough camera pixels.");
            return false;
        }

        Color32[] fullSource = nativeColors.ToArray();
        CropSource(
            fullSource, resolution.x, resolution.y, normalizedCrop,
            out Color32[] source, out int sourceWidth, out int sourceHeight);

        bool fullFrame = normalizedCrop.xMin <= 0f && normalizedCrop.yMin <= 0f &&
                         normalizedCrop.xMax >= 1f && normalizedCrop.yMax >= 1f;
        Vector2[] corners = fullFrame && HasDetectedDocument && _smoothedCorners != null
            ? (Vector2[])_smoothedCorners.Clone()
            : null;
        if (corners == null &&
            !TryFindDocument(source, sourceWidth, sourceHeight, out corners))
        {
            Debug.LogWarning("[DocumentScanner] Document not found. Use a contrasting background and fill more of the view.");
            return false;
        }

        Texture2D result = WarpDocument(source, sourceWidth, sourceHeight, corners);
        if (result == null)
        {
            Debug.LogWarning("[DocumentScanner] Perspective correction failed.");
            return false;
        }

        if (LastScan != null)
        {
            Destroy(LastScan);
        }

        LastScan = result;
        string path = SaveScan(result);
        OnScanComplete?.Invoke(result, path);
        Debug.Log($"[DocumentScanner] Saved: {path}");
        return true;
    }

    private static void CropSource(
        Color32[] input,
        int inputWidth,
        int inputHeight,
        Rect normalizedCrop,
        out Color32[] output,
        out int outputWidth,
        out int outputHeight)
    {
        float xMin = Mathf.Clamp01(normalizedCrop.xMin);
        float yMin = Mathf.Clamp01(normalizedCrop.yMin);
        float xMax = Mathf.Clamp01(normalizedCrop.xMax);
        float yMax = Mathf.Clamp01(normalizedCrop.yMax);
        int x = Mathf.Clamp(Mathf.FloorToInt(xMin * inputWidth), 0, inputWidth - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(yMin * inputHeight), 0, inputHeight - 1);
        outputWidth = Mathf.Clamp(Mathf.CeilToInt((xMax - xMin) * inputWidth), 1, inputWidth - x);
        outputHeight = Mathf.Clamp(Mathf.CeilToInt((yMax - yMin) * inputHeight), 1, inputHeight - y);
        output = new Color32[outputWidth * outputHeight];
        for (int row = 0; row < outputHeight; row++)
        {
            Array.Copy(
                input, (y + row) * inputWidth + x,
                output, row * outputWidth,
                outputWidth);
        }
    }

    IEnumerator PreviewRoutine()
    {
        var wait = new WaitForSeconds(0.25f);
        while (IsPreviewing)
        {
            UpdateDocumentOutline();
            yield return wait;
        }
    }

    void UpdateDocumentOutline()
    {
        if (cameraAccess == null || !cameraAccess.IsPlaying)
        {
            _documentOutline.enabled = false;
            SetDocumentDetected(false);
            return;
        }

        Vector2Int resolution = cameraAccess.CurrentResolution;
        Pose cameraPose = cameraAccess.GetCameraPose();
        NativeArray<Color32> nativeColors = cameraAccess.GetColors();
        if (!nativeColors.IsCreated || nativeColors.Length < resolution.x * resolution.y)
        {
            _documentOutline.enabled = false;
            SetDocumentDetected(false);
            return;
        }

        Color32[] source = nativeColors.ToArray();
        if (!TryFindDocument(source, resolution.x, resolution.y, out Vector2[] corners))
        {
            _stableDetectionFrames = 0;
            _missedDetectionFrames++;
            if (_missedDetectionFrames > 2)
            {
                _documentOutline.enabled = false;
                _smoothedCorners = null;
                SetDocumentDetected(false);
            }
            return;
        }

        _missedDetectionFrames = 0;
        _stableDetectionFrames++;
        if (_smoothedCorners == null)
            _smoothedCorners = (Vector2[])corners.Clone();
        else
        {
            for (int i = 0; i < 4; i++)
                _smoothedCorners[i] = Vector2.Lerp(_smoothedCorners[i], corners[i], 0.38f);
        }

        SetDocumentDetected(_stableDetectionFrames >= 2);
        _documentOutline.enabled = true;
        for (int i = 0; i < 4; i++)
        {
            Vector2 viewport = new Vector2(
                _smoothedCorners[i].x / resolution.x,
                1f - _smoothedCorners[i].y / resolution.y);
            Ray ray = cameraAccess.ViewportPointToRay(viewport, cameraPose);
            _documentOutline.SetPosition(i, ray.GetPoint(0.8f));
        }
        _documentOutline.SetPosition(4, _documentOutline.GetPosition(0));
    }

    void EnsureOutline()
    {
        if (_documentOutline != null)
            return;

        var outlineObject = new GameObject("Document Scan Outline");
        _documentOutline = outlineObject.AddComponent<LineRenderer>();
        _documentOutline.positionCount = 5;
        _documentOutline.loop = false;
        _documentOutline.startWidth = 0.006f;
        _documentOutline.endWidth = 0.006f;
        _documentOutline.useWorldSpace = true;
        _documentOutline.material = MRMaterials.CreateUnlit(new Color(0.15f, 1f, 0.35f, 1f));
    }

    void SetDocumentDetected(bool detected)
    {
        if (HasDetectedDocument == detected)
            return;
        HasDetectedDocument = detected;
        OnDocumentDetectionChanged?.Invoke(detected);
    }

    void OnDisable()
    {
        StopPreview();
    }

    private bool TryFindDocument(Color32[] source, int sourceWidth, int sourceHeight, out Vector2[] corners)
    {
        int width = Mathf.Min(detectionWidth, sourceWidth);
        int height = Mathf.Max(2, Mathf.RoundToInt(sourceHeight * (width / (float)sourceWidth)));
        byte[] gray = new byte[width * height];
        Color32[] sampled = new Color32[width * height];
        long brightnessSum = 0;

        for (int y = 0; y < height; y++)
        {
            int sourceY = Mathf.Min(sourceHeight - 1, Mathf.RoundToInt(y * (sourceHeight - 1f) / (height - 1f)));
            for (int x = 0; x < width; x++)
            {
                int sourceX = Mathf.Min(sourceWidth - 1, Mathf.RoundToInt(x * (sourceWidth - 1f) / (width - 1f)));
                Color32 c = source[sourceY * sourceWidth + sourceX];
                int index = y * width + x;
                sampled[index] = c;
                gray[index] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);
                brightnessSum += gray[index];
            }
        }

        // Paper is commonly a bright, low-saturation connected region. This filled
        // region is more reliable than edge-only detection on low-contrast desks.
        int averageBrightness = Mathf.RoundToInt(brightnessSum / (float)gray.Length);
        int paperThreshold = Mathf.Clamp(averageBrightness + 18, 135, 225);
        bool[] paperMask = new bool[gray.Length];
        for (int i = 0; i < paperMask.Length; i++)
        {
            Color32 c = sampled[i];
            int chroma = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) -
                         Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            paperMask[i] = gray[i] >= paperThreshold && chroma <= 70;
        }
        paperMask = Dilate(paperMask, width, height);
        List<int> paperComponent = FindLargestComponent(paperMask, width, height);
        if (IsPaperCandidate(paperComponent, width, height) &&
            TryExtractCorners(paperComponent, width, height, out Vector2[] detectedPaper))
        {
            corners = ScaleCorners(detectedPaper, width, height, sourceWidth, sourceHeight);
            return true;
        }

        byte[] blurred = BoxBlur(gray, width, height);
        bool[] edges = SobelEdges(blurred, width, height);
        for (int i = 0; i < edgeDilations; i++)
        {
            edges = Dilate(edges, width, height);
        }

        List<int> component = FindLargestComponent(edges, width, height);
        if (component.Count < width + height)
        {
            corners = null;
            return false;
        }

        if (!TryExtractCorners(component, width, height, out Vector2[] detected))
        {
            corners = null;
            return false;
        }

        corners = ScaleCorners(detected, width, height, sourceWidth, sourceHeight);
        return true;
    }

    private bool TryExtractCorners(
        List<int> component,
        int width,
        int height,
        out Vector2[] detected)
    {
        Vector2 topLeft = default;
        Vector2 topRight = default;
        Vector2 bottomRight = default;
        Vector2 bottomLeft = default;
        float minSum = float.MaxValue;
        float maxSum = float.MinValue;
        float minDiff = float.MaxValue;
        float maxDiff = float.MinValue;

        foreach (int index in component)
        {
            float x = index % width;
            float y = index / width;
            float sum = x + y;
            float diff = x - y;

            if (sum < minSum) { minSum = sum; topLeft = new Vector2(x, y); }
            if (sum > maxSum) { maxSum = sum; bottomRight = new Vector2(x, y); }
            if (diff > maxDiff) { maxDiff = diff; topRight = new Vector2(x, y); }
            if (diff < minDiff) { minDiff = diff; bottomLeft = new Vector2(x, y); }
        }

        detected = new[] { topLeft, topRight, bottomRight, bottomLeft };
        float area = PolygonArea(detected);
        if (area < width * height * minimumDocumentArea)
        {
            detected = null;
            return false;
        }
        return true;
    }

    private static Vector2[] ScaleCorners(
        Vector2[] detected,
        int width,
        int height,
        int sourceWidth,
        int sourceHeight)
    {
        float scaleX = sourceWidth / (float)width;
        float scaleY = sourceHeight / (float)height;
        var corners = new Vector2[4];
        for (int i = 0; i < 4; i++)
            corners[i] = new Vector2(detected[i].x * scaleX, detected[i].y * scaleY);
        return corners;
    }

    private static bool IsPaperCandidate(List<int> component, int width, int height)
    {
        if (component.Count < width * height * 0.035f ||
            component.Count > width * height * 0.88f)
            return false;

        int borderPixels = 0;
        foreach (int index in component)
        {
            int x = index % width;
            int y = index / width;
            if (x <= 1 || x >= width - 2 || y <= 1 || y >= height - 2)
                borderPixels++;
        }
        return borderPixels < component.Count * 0.12f;
    }

    private byte[] BoxBlur(byte[] input, int width, int height)
    {
        byte[] output = new byte[input.Length];
        for (int y = 1; y < height - 1; y++)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int sum = 0;
                for (int oy = -1; oy <= 1; oy++)
                {
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        sum += input[(y + oy) * width + x + ox];
                    }
                }
                output[y * width + x] = (byte)(sum / 9);
            }
        }
        return output;
    }

    private bool[] SobelEdges(byte[] input, int width, int height)
    {
        bool[] output = new bool[input.Length];
        int[] magnitudes = new int[input.Length];
        long magnitudeSum = 0;
        int sampleCount = 0;

        for (int y = 1; y < height - 1; y++)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                int gx = -input[i - width - 1] + input[i - width + 1]
                         - 2 * input[i - 1] + 2 * input[i + 1]
                         - input[i + width - 1] + input[i + width + 1];
                int gy = -input[i - width - 1] - 2 * input[i - width] - input[i - width + 1]
                         + input[i + width - 1] + 2 * input[i + width] + input[i + width + 1];
                int magnitude = Mathf.Abs(gx) + Mathf.Abs(gy);
                magnitudes[i] = magnitude;
                magnitudeSum += magnitude;
                sampleCount++;
            }
        }

        int adaptiveThreshold = sampleCount > 0
            ? Mathf.RoundToInt(magnitudeSum / (float)sampleCount * 1.8f)
            : edgeThreshold;
        int threshold = Mathf.Clamp(Mathf.Max(edgeThreshold, adaptiveThreshold), 45, 300);
        for (int i = 0; i < output.Length; i++)
            output[i] = magnitudes[i] >= threshold;
        return output;
    }

    private static bool[] Dilate(bool[] input, int width, int height)
    {
        bool[] output = new bool[input.Length];
        for (int y = 1; y < height - 1; y++)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                bool value = false;
                for (int oy = -1; oy <= 1 && !value; oy++)
                {
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (input[i + oy * width + ox])
                        {
                            value = true;
                            break;
                        }
                    }
                }
                output[i] = value;
            }
        }
        return output;
    }

    private static List<int> FindLargestComponent(bool[] edges, int width, int height)
    {
        bool[] visited = new bool[edges.Length];
        var largest = new List<int>();
        var queue = new Queue<int>();

        for (int start = 0; start < edges.Length; start++)
        {
            if (!edges[start] || visited[start])
            {
                continue;
            }

            var current = new List<int>();
            queue.Enqueue(start);
            visited[start] = true;

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                current.Add(index);
                int x = index % width;
                int y = index / width;

                for (int oy = -1; oy <= 1; oy++)
                {
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0)
                            continue;
                        int nx = x + ox;
                        int ny = y + oy;
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                            continue;
                        int next = ny * width + nx;
                        if (visited[next] || !edges[next])
                            continue;
                        visited[next] = true;
                        queue.Enqueue(next);
                    }
                }
            }

            if (current.Count > largest.Count)
            {
                largest = current;
            }
        }
        return largest;
    }

    private Texture2D WarpDocument(Color32[] source, int sourceWidth, int sourceHeight, Vector2[] corners)
    {
        int width = Mathf.RoundToInt(Mathf.Max(
            Vector2.Distance(corners[0], corners[1]),
            Vector2.Distance(corners[3], corners[2])));
        int height = Mathf.RoundToInt(Mathf.Max(
            Vector2.Distance(corners[0], corners[3]),
            Vector2.Distance(corners[1], corners[2])));

        if (width < 2 || height < 2)
        {
            return null;
        }

        float outputScale = Mathf.Min(1f, maximumOutputSize / (float)Mathf.Max(width, height));
        width = Mathf.Max(2, Mathf.RoundToInt(width * outputScale));
        height = Mathf.Max(2, Mathf.RoundToInt(height * outputScale));

        Vector2[] destination =
        {
            new Vector2(0, 0),
            new Vector2(width - 1, 0),
            new Vector2(width - 1, height - 1),
            new Vector2(0, height - 1)
        };

        double[] homography = SolveHomography(destination, corners);
        if (homography == null)
        {
            return null;
        }

        Color32[] output = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double divisor = homography[6] * x + homography[7] * y + 1.0;
                float sourceX = (float)((homography[0] * x + homography[1] * y + homography[2]) / divisor);
                float sourceY = (float)((homography[3] * x + homography[4] * y + homography[5]) / divisor);
                output[y * width + x] = BilinearSample(source, sourceWidth, sourceHeight, sourceX, sourceY);
            }
        }

        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.SetPixels32(output);
        texture.Apply(false, false);
        return texture;
    }

    private static double[] SolveHomography(Vector2[] from, Vector2[] to)
    {
        var matrix = new double[8, 9];
        for (int i = 0; i < 4; i++)
        {
            double x = from[i].x;
            double y = from[i].y;
            double u = to[i].x;
            double v = to[i].y;
            int row = i * 2;

            matrix[row, 0] = x; matrix[row, 1] = y; matrix[row, 2] = 1;
            matrix[row, 6] = -u * x; matrix[row, 7] = -u * y; matrix[row, 8] = u;
            matrix[row + 1, 3] = x; matrix[row + 1, 4] = y; matrix[row + 1, 5] = 1;
            matrix[row + 1, 6] = -v * x; matrix[row + 1, 7] = -v * y; matrix[row + 1, 8] = v;
        }

        for (int column = 0; column < 8; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < 8; row++)
            {
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                {
                    pivot = row;
                }
            }
            if (Math.Abs(matrix[pivot, column]) < 0.0000001)
            {
                return null;
            }
            for (int c = column; c < 9; c++)
            {
                (matrix[column, c], matrix[pivot, c]) = (matrix[pivot, c], matrix[column, c]);
            }

            double scale = matrix[column, column];
            for (int c = column; c < 9; c++)
            {
                matrix[column, c] /= scale;
            }
            for (int row = 0; row < 8; row++)
            {
                if (row == column) continue;
                double factor = matrix[row, column];
                for (int c = column; c < 9; c++)
                {
                    matrix[row, c] -= factor * matrix[column, c];
                }
            }
        }

        var result = new double[8];
        for (int i = 0; i < 8; i++)
        {
            result[i] = matrix[i, 8];
        }
        return result;
    }

    private static Color32 BilinearSample(Color32[] pixels, int width, int height, float x, float y)
    {
        x = Mathf.Clamp(x, 0, width - 1);
        y = Mathf.Clamp(y, 0, height - 1);
        int x0 = Mathf.FloorToInt(x);
        int y0 = Mathf.FloorToInt(y);
        int x1 = Mathf.Min(x0 + 1, width - 1);
        int y1 = Mathf.Min(y0 + 1, height - 1);
        float tx = x - x0;
        float ty = y - y0;

        Color a = Color.Lerp(pixels[y0 * width + x0], pixels[y0 * width + x1], tx);
        Color b = Color.Lerp(pixels[y1 * width + x0], pixels[y1 * width + x1], tx);
        return Color.Lerp(a, b, ty);
    }

    private static float PolygonArea(Vector2[] points)
    {
        float area = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 a = points[i];
            Vector2 b = points[(i + 1) % points.Length];
            area += a.x * b.y - b.x * a.y;
        }
        return Mathf.Abs(area) * 0.5f;
    }

    private static string SaveScan(Texture2D texture)
    {
        string directory = Path.Combine(Application.persistentDataPath, "Scans");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"Scan_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        File.WriteAllBytes(path, texture.EncodeToPNG());
        return path;
    }
}