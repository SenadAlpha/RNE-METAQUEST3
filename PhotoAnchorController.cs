using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

public class PhotoAnchorController : MonoBehaviour
{
    [SerializeField] private GameObject photoQuadPrefab;
    [SerializeField] private Material unlitMaterial;
    [SerializeField] private SpatialAnchorManager anchorManager;
    [SerializeField] private Transform rightControllerAnchor; // 배치 기준

    GameObject _previewQuad;
    public GameObject CurrentPreview => _previewQuad;
    public event Action<MRNote> OnPhotoCreated;

    void Awake()
    {
        if (anchorManager == null)
            anchorManager = GetComponent<SpatialAnchorManager>();
        if (unlitMaterial == null)
            unlitMaterial = Resources.Load<Material>("MR/MRUnlit");
    }

    public MRNote ShowPreview(Texture2D tex, string imagePath = "")
    {
        // Every capture is a separate note. Never overwrite the previous photo.
        _previewQuad = CreatePhotoObject();
        _previewQuad.name = "PhotoPreview";

        ApplyTexture(_previewQuad, tex, true);
        var note = _previewQuad.GetComponent<MRNote>();
        note.InitializePhoto(imagePath);
        PlaceInFrontOfUser(_previewQuad.transform, 0.8f);
        OnPhotoCreated?.Invoke(note);
        return note;
    }

    public async Task AnchorPreviewAsync(string label)
    {
        if (_previewQuad == null) return;

        await anchorManager.CreateAnchorAsync(
            _previewQuad,
            label,
            "Photo",
            _previewQuad.GetComponent<MRNote>().BuildPayload());

        _previewQuad.name = $"Photo_{label}";
        _previewQuad = null;
    }

    public async Task<OVRSpatialAnchor> AnchorNoteAsync(MRNote note, string label)
    {
        if (note == null || anchorManager == null)
            return null;

        var anchor = await anchorManager.CreateAnchorAsync(
            note.gameObject, label, "Photo", note.BuildPayload());
        if (anchor != null && note.gameObject == _previewQuad)
            _previewQuad = null;
        return anchor;
    }

    public GameObject SpawnAnchoredPhoto(Texture2D tex, Vector3 pos, Quaternion rot, float widthMeters = 0.4f)
    {
        var go = CreatePhotoObject();
        go.transform.SetPositionAndRotation(pos, rot);
        ApplyTexture(go, tex, true);
        go.transform.localScale = new Vector3(widthMeters, widthMeters * ((float)tex.height / tex.width), 1f);
        return go;
    }

    public MRNote RestorePhoto(Transform anchorTransform, string payloadJson)
    {
        var payload = JsonUtility.FromJson<MRNote.NotePayload>(payloadJson);
        if (payload == null || string.IsNullOrEmpty(payload.imagePath) || !File.Exists(payload.imagePath))
        {
            Debug.LogWarning($"[PhotoAnchorController] Image missing: {payload?.imagePath}");
            return null;
        }

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(payload.imagePath)))
        {
            Destroy(texture);
            return null;
        }

        GameObject visual = CreatePhotoObject();
        visual.name = "RestoredPhoto";
        visual.transform.SetParent(anchorTransform, false);
        ApplyTexture(visual, texture, false);
        visual.transform.localScale = MRNote.ReadScale(payload, visual.transform.localScale);
        var note = visual.GetComponent<MRNote>();
        note.InitializePhoto(payload.imagePath);
        note.RestoreVisualSettings(payload);
        OnPhotoCreated?.Invoke(note);
        return note;
    }

    void ApplyTexture(GameObject go, Texture2D tex, bool cloneTexture)
    {
        var rend = go.GetComponent<Renderer>();
        Texture2D displayTexture = cloneTexture ? Instantiate(tex) : tex;
        displayTexture.name = $"{tex.name}_NoteCopy";
        Material mat;
        if (unlitMaterial != null)
        {
            mat = new Material(unlitMaterial);
        }
        else
        {
            mat = MRMaterials.CreateUnlit(Color.white);
        }
        mat.mainTexture = displayTexture;
        if (mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", displayTexture);
        rend.material = mat;

        float aspect = (float)displayTexture.width / displayTexture.height;
        go.transform.localScale = new Vector3(0.62f, 0.62f / aspect, 1f);
    }

    void PlaceInFrontOfUser(Transform t, float distance)
    {
        var cam = Camera.main.transform;
        t.position = cam.position + cam.forward * distance;
        t.rotation = Quaternion.LookRotation(cam.forward, Vector3.up);
    }

    GameObject CreatePhotoObject()
    {
        GameObject go;
        if (photoQuadPrefab != null)
        {
            go = Instantiate(photoQuadPrefab);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        }

        if (go.GetComponent<Collider>() == null)
            go.AddComponent<BoxCollider>();
        if (go.GetComponent<MRNote>() == null)
            go.AddComponent<MRNote>();
        return go;
    }
}