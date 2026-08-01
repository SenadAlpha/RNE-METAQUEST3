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
    [SerializeField, Range(0.05f, 0.8f)] private float minimumDocumentArea = 0.15f;
    [SerializeField, Range(0, 4)] private int edgeDilations = 2;

    [Header("Output")]
    [SerializeField, Range(256, 2048)] private int maximumOutputSize = 1536;

    public event Action<Texture2D, string> OnScanComplete;
    public Texture2D LastScan { get; private set; }
    public bool IsPreviewing { get; private set; }

    LineRenderer _documentOutline;
    Coroutine _previewRoutine;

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
    }

    public void ScanDocument()
    {
        if (cameraAccess == null)
        {
            Debug.LogError("[DocumentScanner] PassthroughCameraAccess is not assigned.");
            return;
        }

        if (!cameraAccess.IsPlaying)
        {
            Debug.LogWarning("[DocumentScanner] Passthrough camera is not ready.");
            return;
        }

        Vector2Int resolution = cameraAccess.CurrentResolution;
        NativeArray<Color32> nativeColors = cameraAccess.GetColors();
        if (!nativeColors.IsCreated || nativeColors.Length < resolution.x * resolution.y)
        {
            Debug.LogError("[DocumentScanner] Could not read passthrough camera pixels.");
            return;
        }

        Color32[] source = nativeColors.ToArray();
        if (!TryFindDocument(source, resolution.x, resolution.y, out Vector2[] corners))
        {
            Debug.LogWarning("[DocumentScanner] Document not found. Use a contrasting background and fill more of the view.");
            return;
        }

        Texture2D result = WarpDocument(source, resolution.x, resolution.y, corners);
        if (result == null)
        {
            Debug.LogWarning("[DocumentScanner] Perspective correction failed.");
            return;
        }

        if (LastScan != null)
        {
            Destroy(LastScan);
        }

        LastScan = result;
        string path = SaveScan(result);
        OnScanComplete?.Invoke(result, path);
        Debug.Log($"[DocumentScanner] Saved: {path}");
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
            return;
        }

        Vector2Int resolution = cameraAccess.CurrentResolution;
        NativeArray<Color32> nativeColors = cameraAccess.GetColors();
        if (!nativeColors.IsCreated || nativeColors.Length < resolution.x * resolution.y)
        {
            _documentOutline.enabled = false;
            return;
        }

        Color32[] source = nativeColors.ToArray();
        if (!TryFindDocument(source, resolution.x, resolution.y, out Vector2[] corners))
        {
            _documentOutline.enabled = false;
            return;
        }

        _documentOutline.enabled = true;
        Pose cameraPose = cameraAccess.GetCameraPose();
        for (int i = 0; i < 4; i++)
        {
            Vector2 viewport = new Vector2(
                corners[i].x / resolution.x,
                corners[i].y / resolution.y);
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
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        _documentOutline.material = new Material(shader);
        _documentOutline.material.color = new Color(0.15f, 1f, 0.35f, 1f);
        if (_documentOutline.material.HasProperty("_BaseColor"))
            _documentOutline.material.SetColor("_BaseColor", new Color(0.15f, 1f, 0.35f, 1f));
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

        for (int y = 0; y < height; y++)
        {
            int sourceY = Mathf.Min(sourceHeight - 1, Mathf.RoundToInt(y * (sourceHeight - 1f) / (height - 1f)));
            for (int x = 0; x < width; x++)
            {
                int sourceX = Mathf.Min(sourceWidth - 1, Mathf.RoundToInt(x * (sourceWidth - 1f) / (width - 1f)));
                Color32 c = source[sourceY * sourceWidth + sourceX];
                gray[y * width + x] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);
            }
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

        Vector2[] detected = { topLeft, topRight, bottomRight, bottomLeft };
        float area = PolygonArea(detected);
        if (area < width * height * minimumDocumentArea)
        {
            corners = null;
            return false;
        }

        float scaleX = sourceWidth / (float)width;
        float scaleY = sourceHeight / (float)height;
        corners = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            corners[i] = new Vector2(detected[i].x * scaleX, detected[i].y * scaleY);
        }
        return true;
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
        int thresholdSquared = edgeThreshold * edgeThreshold;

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
                output[i] = gx * gx + gy * gy >= thresholdSquared;
            }
        }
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
        int[] offsets = { -1, 1, -width, width };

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

                foreach (int offset in offsets)
                {
                    int next = index + offset;
                    if (next < 0 || next >= edges.Length || visited[next] || !edges[next])
                    {
                        continue;
                    }
                    if ((offset == -1 && x == 0) || (offset == 1 && x == width - 1))
                    {
                        continue;
                    }
                    visited[next] = true;
                    queue.Enqueue(next);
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
        string path = Path.Combine(directory, $"Scan_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(path, texture.EncodeToPNG());
        return path;
    }
}