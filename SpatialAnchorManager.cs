using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

public class SpatialAnchorManager : MonoBehaviour
{
    [Serializable]
    public class AnchorRecord
    {
        public string uuid;
        public string label;
        public string prefabType; // "Photo" | "Text"
        public string payloadJson;
    }

    [Serializable]
    class AnchorDatabase { public List<AnchorRecord> anchors = new(); }

    // V2 discards incompatible transforms/payloads made by the first prototype UI.
    const string SaveFile = "spatial_anchors_v2.json";
    AnchorDatabase _db = new();
    readonly Dictionary<Guid, OVRSpatialAnchor> _loaded = new();

    public event Action<OVRSpatialAnchor> OnAnchorCreated;
    public event Action<OVRSpatialAnchor> OnAnchorLoaded;

    void Awake() => LoadDatabase();

    public async Task<OVRSpatialAnchor> CreateAnchorAsync(GameObject target, string label, string type, string payload)
    {
        var anchor = target.GetComponent<OVRSpatialAnchor>();
        if (anchor == null) anchor = target.AddComponent<OVRSpatialAnchor>();

        if (!await anchor.WhenCreatedAsync())
        {
            Debug.LogError("[SpatialAnchorManager] Anchor creation failed.");
            return null;
        }

        if (!await anchor.WhenLocalizedAsync())
        {
            Debug.LogError("[SpatialAnchorManager] Anchor localization failed.");
            return null;
        }

        var saveResult = await anchor.SaveAnchorAsync();
        if (!saveResult.Success)
        {
            Debug.LogError($"[SpatialAnchorManager] Anchor save failed: {saveResult.Status}");
            return null;
        }

        var record = new AnchorRecord
        {
            uuid = anchor.Uuid.ToString(),
            label = label,
            prefabType = type,
            payloadJson = payload
        };
        _db.anchors.RemoveAll(a => a.uuid == record.uuid);
        _db.anchors.Add(record);
        SaveDatabase();

        _loaded[anchor.Uuid] = anchor;
        OnAnchorCreated?.Invoke(anchor);
        return anchor;
    }

    public async Task LoadAllAnchorsAsync()
    {
        if (_db.anchors.Count == 0) return;

        var uuids = _db.anchors.Select(a => new Guid(a.uuid)).ToArray();
        var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();

        var result = await OVRSpatialAnchor.LoadUnboundAnchorsAsync(uuids, unbound);
        if (!result.Success) return;

        foreach (var unboundAnchor in unbound)
        {
            if (!unboundAnchor.Localized && !await unboundAnchor.LocalizeAsync(5))
            {
                Debug.LogWarning($"[SpatialAnchorManager] Failed to localize {unboundAnchor.Uuid}.");
                continue;
            }

            var go = new GameObject($"Anchor_{unboundAnchor.Uuid}");
            var anchor = go.AddComponent<OVRSpatialAnchor>();
            unboundAnchor.BindTo(anchor);
            _loaded[unboundAnchor.Uuid] = anchor;
            OnAnchorLoaded?.Invoke(anchor);
        }
    }

    public AnchorRecord GetRecord(Guid uuid) =>
        _db.anchors.FirstOrDefault(a => a.uuid == uuid.ToString());

    public async Task<bool> RemoveAnchorAsync(OVRSpatialAnchor anchor)
    {
        if (anchor == null)
            return false;

        Guid uuid = anchor.Uuid;
        var result = await anchor.EraseAnchorAsync();
        if (!result.Success)
        {
            Debug.LogError($"[SpatialAnchorManager] Anchor erase failed: {result.Status}");
            return false;
        }

        _loaded.Remove(uuid);
        _db.anchors.RemoveAll(a => a.uuid == uuid.ToString());
        SaveDatabase();
        return true;
    }

    void SaveDatabase()
    {
        string path = Path.Combine(Application.persistentDataPath, SaveFile);
        File.WriteAllText(path, JsonUtility.ToJson(_db, true));
    }

    void LoadDatabase()
    {
        string path = Path.Combine(Application.persistentDataPath, SaveFile);
        if (File.Exists(path))
            _db = JsonUtility.FromJson<AnchorDatabase>(File.ReadAllText(path));
    }
}