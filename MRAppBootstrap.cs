using System;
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
            var result = await mruk.LoadSceneFromDevice(false);
            Debug.Log($"[MRAppBootstrap] MRUK scene load: {result}");
        }

        var runtimeUi = GetComponent<MRProductivityUI>();
        if (runtimeUi == null)
            runtimeUi = gameObject.AddComponent<MRProductivityUI>();
        runtimeUi.Initialize(captureManager, scanner, anchorManager, photoController, textEditor);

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