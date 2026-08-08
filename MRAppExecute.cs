using UnityEngine;

/// <summary>
/// Frontend composition only. Product behavior stays in MRAppManager.
/// Rebuild or replace this class to redesign UI without touching app logic.
/// </summary>
public class MRAppExecute : MonoBehaviour
{
    MRAppManager _manager;
    TextMesh _statusLabel;
    MRWidget _scanCaptureButton;
    string _lastStatus = "A 버튼으로 메뉴 열기";

    public void Initialize(MRAppManager manager)
    {
        _manager = manager;
        _manager.StatusChanged += SetStatus;
        _manager.SelectionChanged += HandleSelectionChanged;
    }

    void OnDestroy()
    {
        if (_manager == null)
            return;
        _manager.StatusChanged -= SetStatus;
        _manager.SelectionChanged -= HandleSelectionChanged;
    }

    public void Rebuild(MRAppMode mode)
    {
        if (_manager == null)
            return;

        _manager.ClearFrontend();
        if (mode == MRAppMode.Scan)
            BuildScanFrontend();
        else
            BuildMainFrontend();
    }

    public void RefreshContext()
    {
        if (_manager?.Selected != null)
            ShowContext(_manager.Selected);
    }

    public void ShowContext(MRNote note)
    {
        if (_manager == null || note == null)
            return;
        BuildContextFrontend(note);
        _manager.ShowContext();
    }

    public void ClearContext()
    {
        _manager?.ClearContext();
    }

    public void RefreshScanState()
    {
        _scanCaptureButton?.SetEnabled(_manager.CanCaptureScan);
        if (_statusLabel != null)
        {
            _statusLabel.text = _manager.CanCaptureScan ? "READY" : "FINDING PAPER";
            MRFontProvider.Refresh(_statusLabel);
        }
    }

    void BuildMainFrontend()
    {
        GameObject panel = _manager.CreatePanel(
            "Main Dock",
            new Vector2(0.24f, 0.075f),
            0.025f,
            MRUITheme.Panel);

        Transform root = panel.transform;

        _manager.AddButton(
            root, "create_text", new Vector3(-0.055f, 0f, -0.01f),
            new Vector2(0.095f, 0.052f), "T", _manager.CreateText);
        _manager.AddButton(
            root, "capture_photo", new Vector3(0.055f, 0f, -0.01f),
            new Vector2(0.095f, 0.052f), "PHOTO", _manager.CapturePhoto);
        _statusLabel = null;
    }

    void BuildContextFrontend(MRNote note)
    {
        _manager.ClearContext();
        bool isText = note.Kind == MRNote.NoteKind.Text;
        GameObject panel = _manager.CreateContextPanel(
            "Selected Component Tools",
            new Vector2(isText ? 0.43f : 0.25f, 0.065f),
            0.018f,
            new Color(0.025f, 0.035f, 0.06f, 0.9f));
        Transform root = panel.transform;

        MRWidget moveButton = _manager.AddButton(
            root, "move", new Vector3(isText ? -0.18f : -0.09f, 0f, -0.01f),
            new Vector2(0.05f, 0.046f), "M", _manager.ToggleMoveMode);
        moveButton.SetSelected(_manager.MoveMode);
        moveButton.SetEnabled(!note.IsAnchored);

        MRWidget scaleButton = _manager.AddHoldButton(
            root, "scale", new Vector3(isText ? -0.12f : -0.03f, 0f, -0.01f),
            new Vector2(0.05f, 0.046f), "S",
            _manager.BeginScaleSelected,
            _manager.UpdateScaleSelected,
            _manager.EndScaleSelected);
        scaleButton.SetEnabled(!note.IsAnchored);

        MRWidget rotationButton = _manager.AddButton(
            root, "rotation", new Vector3(isText ? -0.06f : 0.03f, 0f, -0.01f),
            new Vector2(0.05f, 0.046f),
            note.RotationEnabled ? "R" : "L",
            _manager.ToggleSelectedRotation);
        rotationButton.SetSelected(note.RotationEnabled);
        rotationButton.SetEnabled(!note.IsAnchored);

        if (isText)
        {
            _manager.AddButton(
                root, "alpha_down", new Vector3(0f, 0f, -0.01f),
                new Vector2(0.05f, 0.046f), "A-", () => _manager.ChangeSelectedAlpha(-0.12f));
            _manager.AddButton(
                root, "alpha_up", new Vector3(0.06f, 0f, -0.01f),
                new Vector2(0.05f, 0.046f), "A+", () => _manager.ChangeSelectedAlpha(0.12f));
            _manager.AddButton(
                root, "edit", new Vector3(0.12f, 0f, -0.01f),
                new Vector2(0.05f, 0.046f), "E", _manager.EditSelectedText);
        }

        _manager.AddButton(
            root, "delete", new Vector3(isText ? 0.18f : 0.09f, 0f, -0.01f),
            new Vector2(0.05f, 0.046f), "X", _manager.DeleteSelected,
            normal: new Color(0.28f, 0.07f, 0.09f, 1f),
            hover: MRUITheme.Danger,
            pressed: MRUITheme.Danger);
    }

    void BuildScanFrontend()
    {
        GameObject panel = _manager.CreatePanel(
            "Scan Dock",
            new Vector2(0.4f, 0.14f),
            0.025f,
            MRUITheme.Panel);
        Transform root = panel.transform;

        _statusLabel = _manager.AddLabel(
            root, "ScanHint", "초록 테두리가 문서에 맞으면 촬영",
            new Vector3(0f, 0.042f, -0.009f),
            0.006f, MRUITheme.MutedText);

        _scanCaptureButton = _manager.AddButton(
            root, "scan_capture", new Vector3(-0.085f, -0.022f, -0.01f),
            new Vector2(0.2f, 0.052f), "CAPTURE", _manager.CaptureScan,
            normal: new Color(0.04f, 0.42f, 0.54f, 1f),
            hover: new Color(0.05f, 0.66f, 0.78f, 1f),
            pressed: MRUITheme.Accent);
        _scanCaptureButton.SetEnabled(_manager.CanCaptureScan);
        _manager.AddButton(
            root, "scan_cancel", new Vector3(0.135f, -0.022f, -0.01f),
            new Vector2(0.12f, 0.052f), "B / CANCEL", _manager.CancelScan,
            normal: new Color(0.18f, 0.07f, 0.09f, 1f),
            hover: MRUITheme.Danger,
            pressed: MRUITheme.Danger);
    }

    void HandleSelectionChanged(MRNote note)
    {
        if (note != null)
            ShowContext(note);
        else
            _manager.HideContext();
    }

    void SetStatus(string message)
    {
        _lastStatus = message;
    }
}
