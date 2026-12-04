using UnityEngine;

/// <summary>PlayerPrefs with Yandex cloud synchronization for every game key except chunk voxel maps.</summary>
public static class ClientCloudPlayerPrefs
{
    public static bool HasKey(string key) => ClientCloudPreferences.HasSavedKey(key);
    public static int GetInt(string key, int defaultValue = 0) =>
        ClientCloudPreferences.GetSavedInt(key, defaultValue);
    public static float GetFloat(string key, float defaultValue = 0f) =>
        ClientCloudPreferences.GetSavedFloat(key, defaultValue);
    public static string GetString(string key, string defaultValue = "") =>
        ClientCloudPreferences.GetSavedString(key, defaultValue);

    public static void SetInt(string key, int value)
    {
        PlayerPrefs.SetInt(key, value);
        ClientCloudPreferences.RecordInt(key, value);
    }

    public static void SetFloat(string key, float value)
    {
        PlayerPrefs.SetFloat(key, value);
        ClientCloudPreferences.RecordFloat(key, value);
    }

    public static void SetString(string key, string value)
    {
        PlayerPrefs.SetString(key, value);
        ClientCloudPreferences.RecordString(key, value);
    }

    public static void DeleteKey(string key)
    {
        PlayerPrefs.DeleteKey(key);
        ClientCloudPreferences.RecordDelete(key);
    }

    public static void Save() => PlayerPrefs.Save();
}
