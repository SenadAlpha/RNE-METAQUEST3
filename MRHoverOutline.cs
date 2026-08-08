using UnityEngine;

public class MRHoverOutline : MonoBehaviour
{
    LineRenderer _line;
    Collider _target;

    void Awake()
    {
        _line = gameObject.AddComponent<LineRenderer>();
        _line.useWorldSpace = true;
        _line.loop = true;
        _line.positionCount = 4;
        _line.startWidth = 0.006f;
        _line.endWidth = 0.006f;
        _line.material = MRMaterials.CreateUnlit(MRUITheme.Accent);
        _line.enabled = false;
    }

    public void SetTarget(Collider target)
    {
        _target = target;
        _line.enabled = target != null;
    }

    public void SetStyle(Color color, float width)
    {
        if (_line == null)
            return;
        _line.startWidth = width;
        _line.endWidth = width;
        MRMaterials.SetColor(_line.material, color);
    }

    void LateUpdate()
    {
        if (_target == null)
        {
            _line.enabled = false;
            return;
        }

        Transform targetTransform = _target.transform;
        Bounds localBounds;
        if (_target is BoxCollider box)
            localBounds = new Bounds(box.center, box.size);
        else if (_target is MeshCollider mesh && mesh.sharedMesh != null)
            localBounds = mesh.sharedMesh.bounds;
        else
            localBounds = new Bounds(Vector3.zero, Vector3.one);

        Vector3 min = localBounds.min;
        Vector3 max = localBounds.max;
        float frontZ = min.z - 0.012f;
        _line.SetPosition(0, targetTransform.TransformPoint(new Vector3(min.x, min.y, frontZ)));
        _line.SetPosition(1, targetTransform.TransformPoint(new Vector3(min.x, max.y, frontZ)));
        _line.SetPosition(2, targetTransform.TransformPoint(new Vector3(max.x, max.y, frontZ)));
        _line.SetPosition(3, targetTransform.TransformPoint(new Vector3(max.x, min.y, frontZ)));
    }
}
