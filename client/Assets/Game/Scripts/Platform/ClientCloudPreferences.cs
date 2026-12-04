using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using LZStringCSharp;
using UnityEngine;

[Serializable]
public sealed class ClientTutorialProgress
{
    public string key;
    public int step;
    public bool started;
}

[Serializable]
public sealed class ClientSavedValue
{
    public string key;
    public string kind;
    public string value;
}

[Serializable]
public sealed class ClientPreferencesData
{
    public int version = 2;
    public float sensitivity;
    public float volume;
    public int viewDistance;
    public bool fullscreen;
    public bool offlineDeathDrops;
    public bool keepConnectionInBackground;
    public bool ambientOcclusion;
    public int mobileControlScheme;
    public bool hasSelectedLanguage;
    public string selectedLanguage;
    public bool firstLaunchSeen;
    public string lastServerId;
    public ClientTutorialProgress[] tutorials = Array.Empty<ClientTutorialProgress>();
    public ClientSavedValue[] values = Array.Empty<ClientSavedValue>();
}

/// <summary>Synchronizes all game PlayerPrefs except chunk voxel maps through Yandex Player data.</summary>
public sealed class ClientCloudPreferences : MonoBehaviour
{
    private static ClientCloudPreferences instance;
    private ClientPreferencesData data;
    private readonly Dictionary<string, ClientSavedValue> values = new Dictionary<string, ClientSavedValue>();
    private readonly Dictionary<string, ClientSavedValue> earlyWrites = new Dictionary<string, ClientSavedValue>();
    private readonly Dictionary<string, ClientSavedValue> dirtyWrites = new Dictionary<string, ClientSavedValue>();
    private readonly Dictionary<string, ClientSavedValue> carryWrites = new Dictionary<string, ClientSavedValue>();
    private int mutationVersion;
    private int inFlightVersion;
    private string inFlightRequestId;
    private bool allowLocalMigration;
    private bool loaded;
    private bool ready;
    private bool changedBeforeLoad;
    private bool pendingSave;
    private float saveAt;
    private float lastSaveAt = -10f;
    private float loadRetryAt;
    private float loadRetryDelay = 10f;
    private Type pluginType;
    private FieldInfo savesField;
    private FieldInfo preferencesField;
    private FieldInfo requestIdField;
    private FieldInfo loadedField;
    private FieldInfo loadedEventField;
    private FieldInfo loadingEventField;
    private FieldInfo loadFailedEventField;
    private FieldInfo saveFailedEventField;
    private FieldInfo saveSucceededEventField;
    private PropertyInfo sdkEnabledProperty;
    private MethodInfo saveProgressMethod;
    private MethodInfo loadCloudMethod;
    private Action loadedHandler;
    private Action loadingHandler;
    private Action loadFailedHandler;
    private Action saveFailedHandler;
    private Action<string> saveSucceededHandler;

    public static event Action Loaded;
    public static event Action Ready;
    public static bool IsReady => instance == null || instance.ready;

    public void Initialize()
    {
        instance = this;
        if (Application.platform != RuntimePlatform.WebGLPlayer) { ready = true; return; }
        // Local WebGL development has no Yandex Player object.
        Uri uri;
        if (Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out uri) &&
            (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
        { ready = true; return; }
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            pluginType = assembly.GetType("YG.YG2");
            if (pluginType != null) break;
        }
        if (pluginType == null) { Debug.LogWarning("Client cloud preferences: PluginYG2 is unavailable."); ready = true; return; }
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        savesField = pluginType.GetField("saves", flags);
        loadedField = pluginType.GetField("cloudSavesLoaded", flags);
        loadedEventField = pluginType.GetField("onCloudSavesLoaded", flags);
        loadingEventField = pluginType.GetField("onCloudSavesLoading", flags);
        loadFailedEventField = pluginType.GetField("onCloudSavesLoadFailed", flags);
        saveFailedEventField = pluginType.GetField("onCloudSaveFailed", flags);
        saveSucceededEventField = pluginType.GetField("onCloudSaveSucceeded", flags);
        sdkEnabledProperty = pluginType.GetProperty("isSDKEnabled", flags);
        saveProgressMethod = pluginType.GetMethod("SaveProgress", flags, null, Type.EmptyTypes, null);
        loadCloudMethod = pluginType.Assembly.GetType("YG.Insides.YGInsides")
            ?.GetMethod("LoadCloud", flags, null, Type.EmptyTypes, null);
        preferencesField = savesField?.FieldType.GetField("voxalonClientPreferences", BindingFlags.Public | BindingFlags.Instance);
        requestIdField = savesField?.FieldType.GetField("voxalonSaveRequestId", BindingFlags.Public | BindingFlags.Instance);
        if (savesField == null || loadedField == null || loadedEventField == null || loadingEventField == null ||
            loadFailedEventField == null || saveFailedEventField == null || saveSucceededEventField == null ||
            sdkEnabledProperty == null || saveProgressMethod == null || preferencesField == null ||
            requestIdField == null)
        {
            Debug.LogError("Client cloud preferences: PluginYG2 storage contract is incomplete.");
            ready = true;
            return;
        }
        loadedHandler = OnCloudLoaded;
        loadingHandler = OnCloudLoadStarted;
        loadFailedHandler = OnCloudLoadFailed;
        saveFailedHandler = OnCloudSaveFailed;
        saveSucceededHandler = OnCloudSaveSucceeded;
        loadedEventField.SetValue(null, Delegate.Combine(loadedEventField.GetValue(null) as Delegate, loadedHandler));
        loadingEventField.SetValue(null, Delegate.Combine(loadingEventField.GetValue(null) as Delegate, loadingHandler));
        loadFailedEventField.SetValue(null, Delegate.Combine(loadFailedEventField.GetValue(null) as Delegate, loadFailedHandler));
        saveFailedEventField.SetValue(null, Delegate.Combine(saveFailedEventField.GetValue(null) as Delegate, saveFailedHandler));
        saveSucceededEventField.SetValue(null, Delegate.Combine(saveSucceededEventField.GetValue(null) as Delegate, saveSucceededHandler));
        if ((bool)loadedField.GetValue(null)) OnCloudLoaded();
    }

    public static void PreferencesChanged()
    {
        if (instance == null) return;
        if (!instance.loaded) { instance.changedBeforeLoad = true; return; }
        instance.CapturePreferences();
        instance.QueueSave();
    }

    private static bool IsChunkKey(string key) => key != null && key.StartsWith("Chunk", StringComparison.Ordinal);

    private static bool IsUserSettingKey(string key) => key == ProductSettings.SensitivityKey ||
        key == ProductSettings.MasterVolumeKey || key == ProductSettings.ViewDistanceKey ||
        key == ProductSettings.FullscreenKey || key == ProductSettings.OfflineDeathDropsKey ||
        key == ProductSettings.KeepOnlineConnectionInBackgroundKey || key == "gfx_ao_shadows" ||
        key == MobileControlSchemeSettings.PreferenceKey ||
        key == PlatformLanguageBridge.UserLanguagePreferenceKey || key == "viewmodiferforSDistance" ||
        key == "langYG";

    public static bool HasSavedKey(string key)
    {
        if (IsChunkKey(key) || instance == null || !instance.loaded) return PlayerPrefs.HasKey(key);
        if (instance.values.TryGetValue(key, out ClientSavedValue entry)) return entry.kind != "deleted";
        return instance.allowLocalMigration && PlayerPrefs.HasKey(key);
    }

    public static int GetSavedInt(string key, int fallback = 0)
    {
        if (IsChunkKey(key) || instance == null || !instance.loaded) return PlayerPrefs.GetInt(key, fallback);
        if (instance.values.TryGetValue(key, out ClientSavedValue entry))
            return entry.kind == "int" && int.TryParse(entry.value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int value) ? value : fallback;
        if (instance.allowLocalMigration && PlayerPrefs.HasKey(key))
        {
            int value = PlayerPrefs.GetInt(key, fallback);
            instance.PutValue(key, "int", value.ToString(CultureInfo.InvariantCulture));
            return value;
        }
        return fallback;
    }

    public static float GetSavedFloat(string key, float fallback = 0f)
    {
        if (IsChunkKey(key) || instance == null || !instance.loaded) return PlayerPrefs.GetFloat(key, fallback);
        if (instance.values.TryGetValue(key, out ClientSavedValue entry))
            return entry.kind == "float" && float.TryParse(entry.value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out float value) ? value : fallback;
        if (instance.allowLocalMigration && PlayerPrefs.HasKey(key))
        {
            float value = PlayerPrefs.GetFloat(key, fallback);
            instance.PutValue(key, "float", value.ToString("R", CultureInfo.InvariantCulture));
            return value;
        }
        return fallback;
    }

    public static string GetSavedString(string key, string fallback = "")
    {
        if (IsChunkKey(key) || instance == null || !instance.loaded) return PlayerPrefs.GetString(key, fallback);
        if (instance.values.TryGetValue(key, out ClientSavedValue entry))
            return entry.kind == "string" ? entry.value : fallback;
        if (instance.allowLocalMigration && PlayerPrefs.HasKey(key))
        {
            string value = PlayerPrefs.GetString(key, fallback);
            instance.PutValue(key, "string", value);
            return value;
        }
        return fallback;
    }

    public static void RecordInt(string key, int value) =>
        instance?.PutValue(key, "int", value.ToString(CultureInfo.InvariantCulture));
    public static void RecordFloat(string key, float value) =>
        instance?.PutValue(key, "float", value.ToString("R", CultureInfo.InvariantCulture));
    public static void RecordString(string key, string value) =>
        instance?.PutValue(key, "string", value);
    public static void RecordDelete(string key) => instance?.PutValue(key, "deleted", null);

    private void PutValue(string key, string kind, string value)
    {
        if (string.IsNullOrEmpty(key) || IsChunkKey(key)) return;
        var entry = new ClientSavedValue { key = key, kind = kind, value = value };
        if (!loaded) { earlyWrites[key] = entry; return; }
        if (values.TryGetValue(key, out ClientSavedValue old) && old.kind == kind && old.value == value)
            return;
        values[key] = entry;
        dirtyWrites[key] = entry;
        mutationVersion++;
        QueueSave();
    }

    private void OverlayPendingValue(ClientSavedValue entry)
    {
        values[entry.key] = entry;
        dirtyWrites[entry.key] = entry;
        mutationVersion++;
    }

    private void MigrateLocalKey(string key, string kind)
    {
        if (!PlayerPrefs.HasKey(key) || values.ContainsKey(key) || IsChunkKey(key)) return;
        if (kind == "int") PutValue(key, kind, PlayerPrefs.GetInt(key).ToString(CultureInfo.InvariantCulture));
        else if (kind == "float") PutValue(key, kind, PlayerPrefs.GetFloat(key).ToString("R", CultureInfo.InvariantCulture));
        else PutValue(key, "string", PlayerPrefs.GetString(key));
    }

    private void MigrateKnownLocalKeys()
    {
        string[] ints = { ProductSettings.ViewDistanceKey, ProductSettings.FullscreenKey,
            ProductSettings.OfflineDeathDropsKey, ProductSettings.KeepOnlineConnectionInBackgroundKey,
            "gfx_ao_shadows", MobileControlSchemeSettings.PreferenceKey,
            GameBootstrap.FirstLaunchSeenPreferenceKey, "viewmodiferforSDistance", "OfflineWorldSeed",
            "OfflineStarterGrantedV2", "camdist" };
        string[] floats = { ProductSettings.SensitivityKey, ProductSettings.MasterVolumeKey };
        string[] strings = { PlatformLanguageBridge.UserLanguagePreferenceKey,
            StartupAccountView.LastServerIdPreferenceKey, "PlayerPos", "Inventory.ContainerV2",
            "OfflineContainersV1", "OfflineLifeV1", "OfflineDropsV1",
            "network_guest_player_id", "network_guest_token", "voxalon_identity_credential_v1",
            "voxalon_identity_credential_v1:local", "voxalon_identity_credential_v1:local-test",
            "voxalon_identity_credential_v1:eu-an",
            "voxalon_analytics_installation_v1", "voxalon_analytics_queue_v1" };
        foreach (string key in ints) MigrateLocalKey(key, "int");
        foreach (string key in floats) MigrateLocalKey(key, "float");
        foreach (string key in strings) MigrateLocalKey(key, "string");
        MigrateSdkLocalKey("langYG");
        MigrateSdkLocalKey("WasFirstGameSession_YG");
    }

    private static Type FindSdkLocalStorage()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = assembly.GetType("YG.Utils.LocalStorage");
            if (type != null) return type;
        }
        return null;
    }

    private void MigrateSdkLocalKey(string key)
    {
        if (values.ContainsKey(key)) return;
        Type storage = FindSdkLocalStorage();
        if (storage == null) return;
        try
        {
            bool exists = (bool)storage.GetMethod("HasKey")?.Invoke(null, new object[] { key });
            if (exists)
            {
                string value = storage.GetMethod("GetKey")?.Invoke(null, new object[] { key, "" }) as string;
                PutValue(key, "string", value);
            }
        }
        catch (Exception exception) { Debug.LogWarning("SDK local save migration failed: " + exception.Message); }
    }

    public static int TutorialStep(string key, int localStep, out bool started)
    {
        started = false;
        if (instance == null || !instance.loaded || instance.data == null) return localStep;
        ClientTutorialProgress entry = instance.FindTutorial(key);
        if (entry == null)
        {
            if (localStep > 0) instance.SetTutorial(key, localStep, true);
            return localStep;
        }
        started = entry.started;
        if (localStep > entry.step)
        {
            instance.SetTutorial(key, localStep, true);
            return localStep;
        }
        return entry.step;
    }

    public static void TutorialChanged(string key, int step, bool started)
    {
        if (instance == null || !instance.loaded || string.IsNullOrEmpty(key)) return;
        instance.SetTutorial(key, step, started);
    }

    private ClientTutorialProgress FindTutorial(string key)
    {
        if (data?.tutorials == null) return null;
        foreach (ClientTutorialProgress entry in data.tutorials)
            if (entry != null && entry.key == key) return entry;
        return null;
    }

    private void SetTutorial(string key, int step, bool started)
    {
        if (string.IsNullOrEmpty(key)) return;
        ClientTutorialProgress entry = FindTutorial(key);
        if (entry == null)
        {
            var previous = data.tutorials ?? Array.Empty<ClientTutorialProgress>();
            // Bound the cloud payload; the oldest pack is replaced after 64 distinct packs.
            int length = Math.Min(previous.Length + 1, 64);
            var next = new ClientTutorialProgress[length];
            int copy = Math.Min(previous.Length, length - 1);
            if (copy > 0) Array.Copy(previous, previous.Length - copy, next, 0, copy);
            entry = new ClientTutorialProgress { key = key };
            next[length - 1] = entry;
            data.tutorials = next;
        }
        if (step <= entry.step && (!started || entry.started)) return;
        entry.step = Math.Max(entry.step, step);
        entry.started |= started;
        QueueSave();
    }

    private void OnCloudLoaded()
    {
        ClientPreferencesData cloud = null;
        object saves = savesField?.GetValue(null);
        string encoded = saves == null ? null : preferencesField.GetValue(saves) as string;
        if (!string.IsNullOrEmpty(encoded))
        {
            try
            {
                string json = encoded.StartsWith("LZ2:", StringComparison.Ordinal)
                    ? LZString.DecompressFromBase64(encoded.Substring(4))
                    : Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                cloud = JsonUtility.FromJson<ClientPreferencesData>(json);
            }
            catch (Exception exception) { Debug.LogWarning("Client cloud preferences are invalid: " + exception.Message); }
        }
        pendingSave = false;
        if (!string.IsNullOrEmpty(encoded) && (cloud == null || cloud.version < 1 || cloud.version > 2))
        {
            Debug.LogWarning("Client cloud preferences have an unsupported format; local settings remain active.");
            ready = true;
            Ready?.Invoke();
            return;
        }
        values.Clear();
        if (cloud != null && cloud.version == 2)
        {
            data = cloud;
            if (cloud.values != null)
                foreach (ClientSavedValue entry in cloud.values)
                    if (entry != null && !string.IsNullOrEmpty(entry.key) && !IsChunkKey(entry.key))
                        values[entry.key] = entry;
            foreach (ClientSavedValue entry in earlyWrites.Values)
                if (!values.ContainsKey(entry.key) || changedBeforeLoad && IsUserSettingKey(entry.key))
                    OverlayPendingValue(entry);
            foreach (ClientSavedValue entry in carryWrites.Values) OverlayPendingValue(entry);
            ApplySavedValues();
            allowLocalMigration = false;
            if (changedBeforeLoad || earlyWrites.Count > 0 || carryWrites.Count > 0) QueueSave();
        }
        else if (cloud != null && cloud.version == 1)
        {
            data = cloud;
            if (changedBeforeLoad) CapturePreferences();
            else ApplyPreferences();
            data.version = 2;
            loaded = true;
            allowLocalMigration = true;
            MigrateKnownLocalKeys();
            foreach (ClientSavedValue entry in earlyWrites.Values) OverlayPendingValue(entry);
            foreach (ClientSavedValue entry in carryWrites.Values) OverlayPendingValue(entry);
            QueueSave();
        }
        else
        {
            data = new ClientPreferencesData();
            loaded = true;
            allowLocalMigration = true;
            CapturePreferences();
            MigrateKnownLocalKeys();
            foreach (ClientSavedValue entry in earlyWrites.Values) OverlayPendingValue(entry);
            foreach (ClientSavedValue entry in carryWrites.Values) OverlayPendingValue(entry);
            QueueSave(); // One-time migration of existing local preferences.
        }
        loaded = true;
        ready = true;
        loadRetryAt = 0f;
        loadRetryDelay = 10f;
        changedBeforeLoad = false;
        earlyWrites.Clear();
        carryWrites.Clear();
        ApplyRuntimeSettings();
        Loaded?.Invoke();
        Ready?.Invoke();
    }

    private void ApplySavedValues()
    {
        foreach (ClientSavedValue entry in values.Values)
        {
            if (entry.key == "langYG" || entry.key == "WasFirstGameSession_YG")
            {
                ApplySdkLocalValue(entry);
                continue;
            }
            if (entry.kind == "deleted") PlayerPrefs.DeleteKey(entry.key);
            else if (entry.kind == "int" && int.TryParse(entry.value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int integer)) PlayerPrefs.SetInt(entry.key, integer);
            else if (entry.kind == "float" && float.TryParse(entry.value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out float number)) PlayerPrefs.SetFloat(entry.key, number);
            else if (entry.kind == "string") PlayerPrefs.SetString(entry.key, entry.value ?? string.Empty);
        }
        PlayerPrefs.Save();
    }

    private static void ApplySdkLocalValue(ClientSavedValue entry)
    {
        Type storage = FindSdkLocalStorage();
        if (storage == null) return;
        try
        {
            if (entry.kind == "deleted") storage.GetMethod("DeleteKey")?.Invoke(null, new object[] { entry.key });
            else if (entry.kind == "string")
            {
                storage.GetMethod("SetKey")?.Invoke(null, new object[] { entry.key, entry.value ?? "" });
                if (entry.key == "langYG")
                {
                    Type sdk = storage.Assembly.GetType("YG.YG2");
                    string current = sdk?.GetField("lang", BindingFlags.Public | BindingFlags.Static)
                        ?.GetValue(null) as string;
                    if (current != entry.value)
                        sdk?.GetMethod("SwitchLanguage", BindingFlags.Public | BindingFlags.Static)
                            ?.Invoke(null, new object[] { entry.value ?? "ru" });
                }
            }
        }
        catch (Exception exception) { Debug.LogWarning("SDK local save restore failed: " + exception.Message); }
    }

    private void ApplyRuntimeSettings()
    {
        ProductSettings.Apply();
        ProductSettings.NotifySensitivityChanged();
        Chunk.SetAmbientOcclusion(ClientCloudPlayerPrefs.GetInt("gfx_ao_shadows", 1) != 0, true);
        MobileControlSchemeSettings.NotifyRestored();
        FindAnyObjectByType<PlatformLanguageBridge>()?.RestoreFromPreferences();
    }

    private void CapturePreferences()
    {
        if (data == null) data = new ClientPreferencesData();
        data.sensitivity = ProductSettings.Sensitivity;
        data.volume = ProductSettings.MasterVolume;
        data.viewDistance = ProductSettings.ViewDistance;
        data.fullscreen = ProductSettings.Fullscreen;
        data.offlineDeathDrops = ProductSettings.OfflineDeathDropsEnabled;
        data.keepConnectionInBackground = ProductSettings.KeepOnlineConnectionInBackground;
        data.ambientOcclusion = PlayerPrefs.GetInt("gfx_ao_shadows", 1) != 0;
        data.mobileControlScheme = (int)MobileControlSchemeSettings.Current;
        data.hasSelectedLanguage = PlayerPrefs.HasKey(PlatformLanguageBridge.UserLanguagePreferenceKey);
        data.selectedLanguage = data.hasSelectedLanguage
            ? PlayerPrefs.GetString(PlatformLanguageBridge.UserLanguagePreferenceKey) : null;
        data.firstLaunchSeen = PlayerPrefs.GetInt(GameBootstrap.FirstLaunchSeenPreferenceKey, 0) != 0;
        data.lastServerId = PlayerPrefs.GetString(StartupAccountView.LastServerIdPreferenceKey, string.Empty);
    }

    private void ApplyPreferences()
    {
        PlayerPrefs.SetFloat(ProductSettings.SensitivityKey, Mathf.Clamp(data.sensitivity, 1f, 30f));
        PlayerPrefs.SetFloat(ProductSettings.MasterVolumeKey, Mathf.Clamp01(data.volume));
        PlayerPrefs.SetInt(ProductSettings.ViewDistanceKey, ProductSettings.ClampViewDistance(data.viewDistance));
        PlayerPrefs.SetInt(ProductSettings.FullscreenKey, data.fullscreen ? 1 : 0);
        PlayerPrefs.SetInt(ProductSettings.OfflineDeathDropsKey, data.offlineDeathDrops ? 1 : 0);
        PlayerPrefs.SetInt(ProductSettings.KeepOnlineConnectionInBackgroundKey, data.keepConnectionInBackground ? 1 : 0);
        PlayerPrefs.SetInt("gfx_ao_shadows", data.ambientOcclusion ? 1 : 0);
        PlayerPrefs.SetInt(MobileControlSchemeSettings.PreferenceKey, data.mobileControlScheme == 1 ? 1 : 0);
        if (data.hasSelectedLanguage && !string.IsNullOrEmpty(data.selectedLanguage))
            PlayerPrefs.SetString(PlatformLanguageBridge.UserLanguagePreferenceKey, data.selectedLanguage);
        else PlayerPrefs.DeleteKey(PlatformLanguageBridge.UserLanguagePreferenceKey);
        PlayerPrefs.SetInt(GameBootstrap.FirstLaunchSeenPreferenceKey, data.firstLaunchSeen ? 1 : 0);
        if (!string.IsNullOrEmpty(data.lastServerId))
            PlayerPrefs.SetString(StartupAccountView.LastServerIdPreferenceKey, data.lastServerId);
        else PlayerPrefs.DeleteKey(StartupAccountView.LastServerIdPreferenceKey);
        PlayerPrefs.Save();
    }

    private void QueueSave()
    {
        pendingSave = true;
        saveAt = Mathf.Max(Time.unscaledTime + 1f, lastSaveAt + 5f);
    }

    private void Update()
    {
        if (!loaded && loadRetryAt > 0f && Time.unscaledTime >= loadRetryAt && loadCloudMethod != null)
        {
            loadRetryAt = 0f;
            try { loadCloudMethod.Invoke(null, null); }
            catch (Exception exception)
            {
                Debug.LogWarning("Client cloud reload failed: " + exception.Message);
                ScheduleLoadRetry();
            }
        }
        if (loaded && pendingSave && Time.unscaledTime >= saveAt) Save();
    }

    private void ScheduleLoadRetry()
    {
        if (loadCloudMethod == null) return;
        loadRetryAt = Time.unscaledTime + loadRetryDelay;
        loadRetryDelay = Mathf.Min(60f, loadRetryDelay * 2f);
    }

    private void Save()
    {
        if (!loaded || !pendingSave || data == null || pluginType == null ||
            sdkEnabledProperty == null || !(bool)sdkEnabledProperty.GetValue(null)) return;
        pendingSave = false;
        try
        {
            object saves = savesField.GetValue(null);
            data.values = new List<ClientSavedValue>(values.Values).ToArray();
            string encoded = "LZ2:" + LZString.CompressToBase64(JsonUtility.ToJson(data));
            if (Encoding.UTF8.GetByteCount(encoded) > 190000)
            {
                Debug.LogError("Client cloud save exceeds Yandex Player data size; save was deferred.");
                pendingSave = true;
                saveAt = Time.unscaledTime + 30f;
                return;
            }
            preferencesField.SetValue(saves, encoded);
            inFlightRequestId = Guid.NewGuid().ToString("N");
            requestIdField.SetValue(saves, inFlightRequestId);
            inFlightVersion = mutationVersion;
            saveProgressMethod.Invoke(null, null);
            lastSaveAt = Time.unscaledTime;
        }
        catch (Exception exception)
        {
            pendingSave = true;
            saveAt = Time.unscaledTime + 5f;
            Debug.LogWarning("Client cloud preferences could not be saved: " + exception.Message);
        }
    }

    private void OnApplicationPause(bool paused) { if (paused) Save(); }
    private void OnApplicationFocus(bool focused) { if (!focused) Save(); }

    private void OnCloudSaveFailed()
    {
        if (!loaded) return;
        pendingSave = true;
        saveAt = Time.unscaledTime + 10f;
    }

    private void OnCloudSaveSucceeded(string requestId)
    {
        if (requestId == inFlightRequestId && inFlightVersion == mutationVersion && !pendingSave)
            dirtyWrites.Clear();
    }

    private void OnCloudLoadFailed()
    {
        loaded = false;
        pendingSave = false;
        ready = true;
        ScheduleLoadRetry();
        Ready?.Invoke();
    }

    private void OnCloudLoadStarted()
    {
        foreach (ClientSavedValue entry in dirtyWrites.Values) carryWrites[entry.key] = entry;
        loaded = false;
        ready = false;
        pendingSave = false;
        changedBeforeLoad = false;
    }

    private void OnDestroy()
    {
        if (loaded) Save();
        if (loadedEventField != null && loadedHandler != null)
            loadedEventField.SetValue(null, Delegate.Remove(loadedEventField.GetValue(null) as Delegate, loadedHandler));
        if (loadingEventField != null && loadingHandler != null)
            loadingEventField.SetValue(null, Delegate.Remove(loadingEventField.GetValue(null) as Delegate, loadingHandler));
        if (loadFailedEventField != null && loadFailedHandler != null)
            loadFailedEventField.SetValue(null, Delegate.Remove(loadFailedEventField.GetValue(null) as Delegate, loadFailedHandler));
        if (saveFailedEventField != null && saveFailedHandler != null)
            saveFailedEventField.SetValue(null, Delegate.Remove(saveFailedEventField.GetValue(null) as Delegate, saveFailedHandler));
        if (saveSucceededEventField != null && saveSucceededHandler != null)
            saveSucceededEventField.SetValue(null, Delegate.Remove(saveSucceededEventField.GetValue(null) as Delegate, saveSucceededHandler));
        if (instance == this) instance = null;
    }
}
