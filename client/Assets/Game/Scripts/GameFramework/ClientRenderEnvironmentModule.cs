using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Applies game-scoped lighting and restores shared settings when the game stops.</summary>
public sealed class ClientRenderEnvironmentModule : ClientGameModuleBehaviour
{
    [Header("Ambient")]
    [SerializeField] private Color ambientColor = new Color(.56f, .62f, .7f, 1f);
    [SerializeField, Range(0f, 2f)] private float ambientIntensity = 1f;
    [SerializeField] private bool disableSceneFog = true;

    [Header("Key light")]
    [SerializeField] private Color lightColor = new Color(1f, .91f, .78f, 1f);
    [SerializeField, Min(0f)] private float lightIntensity = 1.25f;
    [SerializeField] private Vector3 lightEulerAngles = new Vector3(50f, -30f, 0f);
    [SerializeField] private bool enableShadows = true;
    [SerializeField, Min(0f)] private float shadowDistance = 70f;

    private Light keyLight;
    private AmbientMode previousAmbientMode;
    private Color previousAmbientLight, previousAmbientSkyColor, previousAmbientEquatorColor, previousAmbientGroundColor;
    private float previousAmbientIntensity, previousReflectionIntensity;
    private bool previousFog, settingsCaptured;
    private FogMode previousFogMode;
    private Color previousFogColor;
    private float previousFogDensity, previousFogStartDistance, previousFogEndDistance;
    private ShadowQuality previousShadows;
    private ShadowResolution previousShadowResolution;
    private float previousShadowDistance;

    public override void StartModule()
    {
        CaptureSettings();
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = ambientColor;
        RenderSettings.ambientIntensity = ambientIntensity;
        if (disableSceneFog) RenderSettings.fog = false;
        RenderSettings.reflectionIntensity = .8f;

        if (enableShadows)
        {
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.High;
            QualitySettings.shadowDistance = shadowDistance;
        }

        var lightObject = new GameObject("Client Key Light");
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localRotation = Quaternion.Euler(lightEulerAngles);
        keyLight = lightObject.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.color = lightColor;
        keyLight.intensity = lightIntensity;
        keyLight.shadows = enableShadows ? LightShadows.Soft : LightShadows.None;
        keyLight.shadowStrength = .78f;
        keyLight.renderMode = LightRenderMode.ForcePixel;
    }

    public override void StopModule()
    {
        if (keyLight != null)
        {
            if (Application.isPlaying) Destroy(keyLight.gameObject);
            else DestroyImmediate(keyLight.gameObject);
            keyLight = null;
        }
        if (!settingsCaptured) return;

        RenderSettings.ambientMode = previousAmbientMode;
        RenderSettings.ambientLight = previousAmbientLight;
        RenderSettings.ambientSkyColor = previousAmbientSkyColor;
        RenderSettings.ambientEquatorColor = previousAmbientEquatorColor;
        RenderSettings.ambientGroundColor = previousAmbientGroundColor;
        RenderSettings.ambientIntensity = previousAmbientIntensity;
        RenderSettings.fog = previousFog;
        RenderSettings.fogMode = previousFogMode;
        RenderSettings.fogColor = previousFogColor;
        RenderSettings.fogDensity = previousFogDensity;
        RenderSettings.fogStartDistance = previousFogStartDistance;
        RenderSettings.fogEndDistance = previousFogEndDistance;
        RenderSettings.reflectionIntensity = previousReflectionIntensity;
        QualitySettings.shadows = previousShadows;
        QualitySettings.shadowResolution = previousShadowResolution;
        QualitySettings.shadowDistance = previousShadowDistance;
        settingsCaptured = false;
    }

    private void CaptureSettings()
    {
        previousAmbientMode = RenderSettings.ambientMode;
        previousAmbientLight = RenderSettings.ambientLight;
        previousAmbientSkyColor = RenderSettings.ambientSkyColor;
        previousAmbientEquatorColor = RenderSettings.ambientEquatorColor;
        previousAmbientGroundColor = RenderSettings.ambientGroundColor;
        previousAmbientIntensity = RenderSettings.ambientIntensity;
        previousFog = RenderSettings.fog;
        previousFogMode = RenderSettings.fogMode;
        previousFogColor = RenderSettings.fogColor;
        previousFogDensity = RenderSettings.fogDensity;
        previousFogStartDistance = RenderSettings.fogStartDistance;
        previousFogEndDistance = RenderSettings.fogEndDistance;
        previousReflectionIntensity = RenderSettings.reflectionIntensity;
        previousShadows = QualitySettings.shadows;
        previousShadowResolution = QualitySettings.shadowResolution;
        previousShadowDistance = QualitySettings.shadowDistance;
        settingsCaptured = true;
    }
}
