using System;
using Meta.XR;
using Meta.XR.MRUtilityKit;
using UnityEngine;

public class MRAppBootstrap : MonoBehaviour
{
    [SerializeField] private SpatialAnchorManager anchorManager;
    [SerializeField] private CameraCaptureManager captureManager;
    [SerializeField] private DocumentScanner scanner;
    [SerializeField] private PhotoAnchorController photoController;
    [SerializeField] private TextEditorManager textEditor;

    void Awake()
    {
        if (anchorManager == null) anchorManager = GetComponent<SpatialAnchorManager>();
        if (captureManager == null) captureManager = GetComponent<CameraCaptureManager>();
        if (scanner == null) scanner = GetComponent<DocumentScanner>();
        if (photoController == null) photoController = GetComponent<PhotoAnchorController>();
        if (textEditor == null) textEditor = GetComponent<TextEditorManager>();

        if (GetComponent<MRPassthroughBootstrap>() == null)
            gameObject.AddComponent<MRPassthroughBootstrap>();

#if UNITY_EDITOR
        // Passthrough Camera Access is Android/Quest only. Disable in Editor to avoid spam.
        foreach (var cameraAccess in FindObjectsByType<PassthroughCameraAccess>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            cameraAccess.enabled = false;
        }
#endif

        captureManager.OnCaptureComplete += HandleImageCreated;
        scanner.OnScanComplete += HandleImageCreated;
        anchorManager.OnAnchorLoaded += RestoreLoadedAnchor;
    }

    async void Start()
    {
        MRUK mruk = MRUK.Instance;
        if (mruk == null)
            mruk = gameObject.AddComponent<MRUK>();

        if (mruk.Rooms.Count == 0)
        {
            // Request Scene Capture when room data is missing; wall placement depends on it.
            var result = await mruk.LoadSceneFromDevice(true);
            Debug.Log($"[MRAppBootstrap] MRUK scene load: {result}");
        }

        // Manager owns behavior; Execute owns frontend composition.
        // Keep the old prototype disabled if it exists in a saved scene.
        var legacyUi = GetComponent<MRProductivityUI>();
        if (legacyUi != null)
            legacyUi.enabled = false;

        var manager = GetComponent<MRAppManager>();
        if (manager == null)
            manager = gameObject.AddComponent<MRAppManager>();
        manager.Initialize(captureManager, scanner, anchorManager, photoController, textEditor);

        var execute = GetComponent<MRAppExecute>();
        if (execute == null)
            execute = gameObject.AddComponent<MRAppExecute>();
        execute.Initialize(manager);
        manager.AttachExecute(execute);

        await anchorManager.LoadAllAnchorsAsync();
    }

    void OnDestroy()
    {
        if (captureManager != null) captureManager.OnCaptureComplete -= HandleImageCreated;
        if (scanner != null) scanner.OnScanComplete -= HandleImageCreated;
        if (anchorManager != null) anchorManager.OnAnchorLoaded -= RestoreLoadedAnchor;
    }

    void HandleImageCreated(Texture2D texture, string path)
    {
        photoController.ShowPreview(texture, path);
    }

    void RestoreLoadedAnchor(OVRSpatialAnchor anchor)
    {
        SpatialAnchorManager.AnchorRecord record = anchorManager.GetRecord(anchor.Uuid);
        if (record == null)
            return;

        if (string.Equals(record.prefabType, "Photo", StringComparison.OrdinalIgnoreCase))
            photoController.RestorePhoto(anchor.transform, record.payloadJson);
        else if (string.Equals(record.prefabType, "Text", StringComparison.OrdinalIgnoreCase))
            textEditor.RestoreText(anchor.transform, record.payloadJson);
    }

    // UI 버튼 / 컨트롤러에 연결
    public void OnCaptureButton() => captureManager.CaptureScene();
    public void OnScanButton() => scanner.ScanDocument();
    public void OnAttachPhotoButton()
    {
        if (captureManager.LastCapture != null)
            photoController.ShowPreview(captureManager.LastCapture);
    }
    public async void OnConfirmPhotoAnchor() =>
        await photoController.AnchorPreviewAsync("Photo");
    public void OnInsertTextButton() => textEditor.BeginEdit();
    public async void OnConfirmTextAnchor() =>
        await textEditor.CommitAnchorAsync("Text");
}