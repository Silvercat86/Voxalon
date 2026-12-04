using UnityEngine;

/// <summary>Client settings cached locally and synchronized to Yandex Player data.</summary>
public static class ProductSettings
{
    private static bool voxelRuntimeEnabled = true;
    public static readonly bool RealMoneyPurchasesEnabled = false;
    // Pre-WebGL profile range: 3/5/7 chunks (49/121/225 square candidates). Retune only
    // after measuring the real browser build, rather than exposing the old unsafe 16 range.
    public const int MinimumViewDistance = 3;
    public const int DefaultViewDistance = 5;
    public const int MaximumViewDistance = 7;
    public const string SensitivityKey = "sensetive";
    public const string MasterVolumeKey = "settings_master_volume";
    public const string ViewDistanceKey = "camdist";
    public const string FullscreenKey = "settings_fullscreen";
    public const string OfflineDeathDropsKey = "settings_offline_death_drops";
    public const string KeepOnlineConnectionInBackgroundKey = "settings_keep_online_connection_in_background";

    public static event System.Action<float> SensitivityChanged;
    public static float Sensitivity
    {
        get => Mathf.Clamp(ClientCloudPlayerPrefs.GetFloat(SensitivityKey, 8f), 1f, 30f);
        set
        {
            float clamped = Mathf.Clamp(value, 1f, 30f);
            SaveFloat(SensitivityKey, clamped);
            SensitivityChanged?.Invoke(clamped);
        }
    }
    public static float MasterVolume { get => Mathf.Clamp01(ClientCloudPlayerPrefs.GetFloat(MasterVolumeKey, 1f)); set { AudioListener.volume = Mathf.Clamp01(value); SaveFloat(MasterVolumeKey, AudioListener.volume); } }
    public static event System.Action<int> ViewDistanceChanged;
    public static int ViewDistance { get => ClampViewDistance(ClientCloudPlayerPrefs.GetInt(ViewDistanceKey, DefaultViewDistance)); set { int clamped = ClampViewDistance(value); ClientCloudPlayerPrefs.SetInt(ViewDistanceKey, clamped); ApplyViewDistance(); ViewDistanceChanged?.Invoke(clamped); ClientCloudPlayerPrefs.Save(); ClientCloudPreferences.PreferencesChanged(); } }
    public static bool Fullscreen { get => ClientCloudPlayerPrefs.GetInt(FullscreenKey, Screen.fullScreen ? 1 : 0) != 0; set { Screen.fullScreen = value; ClientCloudPlayerPrefs.SetInt(FullscreenKey, value ? 1 : 0); ClientCloudPlayerPrefs.Save(); ClientCloudPreferences.PreferencesChanged(); } }
    public static bool OfflineDeathDropsEnabled
    {
        get => ClientCloudPlayerPrefs.GetInt(OfflineDeathDropsKey, 0) != 0;
        set { ClientCloudPlayerPrefs.SetInt(OfflineDeathDropsKey, value ? 1 : 0); ClientCloudPlayerPrefs.Save(); ClientCloudPreferences.PreferencesChanged(); }
    }
    public static bool KeepOnlineConnectionInBackground
    {
        get => ClientCloudPlayerPrefs.GetInt(KeepOnlineConnectionInBackgroundKey, 1) != 0;
        set
        {
            ClientCloudPlayerPrefs.SetInt(KeepOnlineConnectionInBackgroundKey, value ? 1 : 0);
            Application.runInBackground = value;
            ClientCloudPlayerPrefs.Save();
            ClientCloudPreferences.PreferencesChanged();
        }
    }

    public static void Apply()
    {
        AudioListener.volume = MasterVolume;
        Screen.fullScreen = Fullscreen;
        Application.runInBackground = KeepOnlineConnectionInBackground;
        ApplyViewDistance();
        ViewDistanceChanged?.Invoke(ViewDistance);
    }

    public static void ConfigureVoxelRuntime(bool enabled) => voxelRuntimeEnabled = enabled;

    private static void ApplyViewDistance()
    {
        if (voxelRuntimeEnabled && Camera.main != null)
            Camera.main.farClipPlane = ViewDistance * VoxelData.ChunkWidth * 1.5f;
    }

    public static int ClampViewDistance(int value) => Mathf.Clamp(value, MinimumViewDistance, MaximumViewDistance);

    private static void SaveFloat(string key, float value)
    {
        ClientCloudPlayerPrefs.SetFloat(key, value); ClientCloudPlayerPrefs.Save(); ClientCloudPreferences.PreferencesChanged();
    }

    public static void NotifySensitivityChanged() => SensitivityChanged?.Invoke(Sensitivity);
}
