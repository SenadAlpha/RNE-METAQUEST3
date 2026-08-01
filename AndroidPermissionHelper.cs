using UnityEngine;

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class AndroidPermissionHelper : MonoBehaviour
{
    void Start()
    {
#if UNITY_ANDROID
        if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            Permission.RequestUserPermission(Permission.Camera);

        if (!Permission.HasUserAuthorizedPermission("horizonos.permission.HEADSET_CAMERA"))
            Permission.RequestUserPermission("horizonos.permission.HEADSET_CAMERA");
#endif
    }
}