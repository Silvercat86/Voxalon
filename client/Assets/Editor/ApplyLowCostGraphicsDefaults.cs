using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// One-shot project setup for lightweight default graphics. Run from
/// Tools > Voxalon > Project > Apply Low-Cost Graphics Defaults.
/// </summary>
public static class ApplyLowCostGraphicsDefaults
{
    private const string MobilePipelinePath = "Assets/Settings/Mobile_RPAsset.asset";
    private const string PcPipelinePath = "Assets/Settings/PC_RPAsset.asset";

    [MenuItem("Tools/Voxalon/Project/Apply Low-Cost Graphics Defaults")]
    private static void Apply()
    {
        var settingsAsset = QualitySettings.GetQualitySettings();
        if (settingsAsset == null)
        {
            Debug.LogError("Could not find the project Quality Settings asset.");
            return;
        }

        Undo.RecordObject(settingsAsset, "Apply Low-Cost Graphics Defaults");
        var qualitySettings = new SerializedObject(settingsAsset);
        qualitySettings.Update();

        var levels = qualitySettings.FindProperty("m_QualitySettings");
        if (levels == null || levels.arraySize == 0)
        {
            Debug.LogError("The project has no quality levels to configure.");
            return;
        }

        var mobileIndex = FindQualityLevel(levels, "Mobile");
        if (mobileIndex < 0)
        {
            Debug.LogError("Could not find the Mobile quality level.");
            return;
        }

        // Make Mobile available on desktop too, so the lightweight preset is
        // the actual default on every platform.
        var mobile = levels.GetArrayElementAtIndex(mobileIndex);
        var excludedPlatforms = mobile.FindPropertyRelative("excludedTargetPlatforms");
        for (var i = excludedPlatforms.arraySize - 1; i >= 0; i--)
        {
            if (excludedPlatforms.GetArrayElementAtIndex(i).stringValue == "Standalone")
                excludedPlatforms.DeleteArrayElementAtIndex(i);
        }

        // Disable Unity's built-in shadow maps in every quality tier. The
        // game's block shading/AO remains controlled by its own settings.
        for (var i = 0; i < levels.arraySize; i++)
        {
            var level = levels.GetArrayElementAtIndex(i);
            SetInt(level, "shadows", 0);
            SetFloat(level, "shadowDistance", 0f);
        }

        // Reduce the default Mobile tier while leaving the PC tier available
        // as an optional higher rendering-quality choice.
        SetInt(mobile, "pixelLightCount", 0);
        SetInt(mobile, "anisotropicTextures", 0);
        SetInt(mobile, "softVegetation", 0);
        SetInt(mobile, "realtimeReflectionProbes", 0);
        SetInt(mobile, "lodBias", 1);

        var platformDefaults = qualitySettings.FindProperty("m_PerPlatformDefaultQuality");
        if (platformDefaults != null)
        {
            for (var i = 0; i < platformDefaults.arraySize; i++)
            {
                var entry = platformDefaults.GetArrayElementAtIndex(i);
                var platformName = entry.FindPropertyRelative("first");
                var qualityIndex = entry.FindPropertyRelative("second");
                if (platformName != null && qualityIndex != null)
                    qualityIndex.intValue = mobileIndex;
            }
        }

        var currentQuality = qualitySettings.FindProperty("m_CurrentQuality");
        if (currentQuality != null)
            currentQuality.intValue = mobileIndex;

        qualitySettings.ApplyModifiedProperties();
        EditorUtility.SetDirty(settingsAsset);

        ConfigurePipeline(MobilePipelinePath, disableHeavyFeatures: true);
        ConfigurePipeline(PcPipelinePath, disableHeavyFeatures: false);

        QualitySettings.SetQualityLevel(mobileIndex, applyExpensiveChanges: true);
        AssetDatabase.SaveAssets();

        Debug.Log("Applied lightweight graphics defaults: Mobile is now the default on all platforms, built-in Unity shadows are disabled, and the project's voxel AO settings are untouched.");
    }

    private static int FindQualityLevel(SerializedProperty levels, string name)
    {
        for (var i = 0; i < levels.arraySize; i++)
        {
            var levelName = levels.GetArrayElementAtIndex(i).FindPropertyRelative("name");
            if (levelName != null && levelName.stringValue == name)
                return i;
        }
        return -1;
    }

    private static void SetInt(SerializedProperty parent, string name, int value)
    {
        var property = parent.FindPropertyRelative(name);
        if (property != null)
            property.intValue = value;
    }

    private static void SetFloat(SerializedProperty parent, string name, float value)
    {
        var property = parent.FindPropertyRelative(name);
        if (property != null)
            property.floatValue = value;
    }

    private static void ConfigurePipeline(string assetPath, bool disableHeavyFeatures)
    {
        var pipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(assetPath);
        if (pipeline == null)
        {
            Debug.LogError($"Could not load render pipeline asset at {assetPath}.");
            return;
        }

        Undo.RecordObject(pipeline, "Apply Low-Cost Graphics Defaults");
        var serializedPipeline = new SerializedObject(pipeline);
        serializedPipeline.Update();

        SetBool(serializedPipeline, "m_MainLightShadowsSupported", false);
        SetBool(serializedPipeline, "m_AdditionalLightShadowsSupported", false);
        SetBool(serializedPipeline, "m_AnyShadowsSupported", false);
        SetBool(serializedPipeline, "m_SoftShadowsSupported", false);
        SetFloat(serializedPipeline, "m_ShadowDistance", 0f);

        if (disableHeavyFeatures)
        {
            SetBool(serializedPipeline, "m_SupportsHDR", false);
            SetBool(serializedPipeline, "m_ReflectionProbeBlending", false);
            SetBool(serializedPipeline, "m_ReflectionProbeBoxProjection", false);
            SetBool(serializedPipeline, "m_ReflectionProbeAtlas", false);
            SetBool(serializedPipeline, "m_SupportsLightCookies", false);
            SetBool(serializedPipeline, "m_SupportDataDrivenLensFlare", false);
            SetBool(serializedPipeline, "m_SupportScreenSpaceLensFlare", false);
        }

        serializedPipeline.ApplyModifiedProperties();
        EditorUtility.SetDirty(pipeline);
    }

    private static void SetBool(SerializedObject serializedObject, string name, bool value)
    {
        var property = serializedObject.FindProperty(name);
        if (property != null)
            property.boolValue = value;
    }

    private static void SetFloat(SerializedObject serializedObject, string name, float value)
    {
        var property = serializedObject.FindProperty(name);
        if (property != null)
            property.floatValue = value;
    }
}
