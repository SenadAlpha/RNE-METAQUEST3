#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Prevents Android manifest / Application Entry conflicts on Quest builds.
/// </summary>
public class MRAndroidBuildSetup : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.Android)
            return;

        ApplyAndroidSettings();
    }

    [MenuItem("MR Tools/Fix Android Build Settings")]
    public static void ApplyAndroidSettings()
    {
#if UNITY_ANDROID
        // Unity 6: only one entry point for release/Quest.
        PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;

        // Both (2) is unsupported on Android. 1 = Input System Package.
        SetActiveInputHandler(1);

        Debug.Log("[MRAndroidBuildSetup] Application Entry = GameActivity, Active Input Handling = Input System Package.");
#endif
    }

    static void SetActiveInputHandler(int value)
    {
        PlayerSettings playerSettings = Resources.FindObjectsOfTypeAll<PlayerSettings>().FirstOrDefault();
        if (playerSettings == null)
        {
            Debug.LogWarning("[MRAndroidBuildSetup] Could not find PlayerSettings asset.");
            return;
        }

        var serialized = new SerializedObject(playerSettings);
        SerializedProperty property = serialized.FindProperty("activeInputHandler");
        if (property == null)
        {
            Debug.LogWarning("[MRAndroidBuildSetup] activeInputHandler property not found. Set it manually in Player Settings.");
            return;
        }

        property.intValue = value;
        serialized.ApplyModifiedProperties();
    }
}
#endif
