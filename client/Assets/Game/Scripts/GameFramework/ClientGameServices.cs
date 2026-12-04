using System;
using System.Collections.Generic;
using UnityEngine;

public interface IClientGameClock
{
    bool IsPaused { get; }
    float TimeScale { get; }
    void SetPaused(bool paused);
    void SetTimeScale(float scale);
}

/// <summary>Runtime-local pause and scale state; it never changes Unity's global timeScale.</summary>
public sealed class ClientGameClock : IClientGameClock
{
    public bool IsPaused { get; private set; }
    public float TimeScale { get; private set; } = 1f;
    public event Action<bool> PauseChanged;
    public void SetPaused(bool paused)
    {
        if (IsPaused == paused) return;
        IsPaused = paused;
        PauseChanged?.Invoke(paused);
    }
    public void SetTimeScale(float scale) => TimeScale = Mathf.Clamp(scale, .01f, 4f);
    public float ScaleDelta(float unscaledDeltaSeconds) => IsPaused ? 0f : Mathf.Max(0f, unscaledDeltaSeconds) * TimeScale;
}

public interface IClientGameAudioService
{
    void PlayOneShot(AudioClip clip, Vector3 position, float volume = 1f, float spatialBlend = 1f);
    void PlayUiOneShot(AudioClip clip, float volume = 1f);
}

public interface IClientGameVisualService
{
    void SetColor(Renderer renderer, string propertyName, Color value, int materialIndex = -1);
    void SetFloat(Renderer renderer, string propertyName, float value, int materialIndex = -1);
    void SetVector(Renderer renderer, string propertyName, Vector4 value, int materialIndex = -1);
    void Restore(Renderer renderer);
}

public interface IClientGameLightingService
{
    void SetEnabled(Light light, bool enabled);
    void SetIntensity(Light light, float intensity);
    void SetColor(Light light, Color color);
}

public interface IClientGameResourceScope
{
    T Own<T>(T disposable) where T : IDisposable;
    T OwnRuntimeObject<T>(T runtimeObject) where T : UnityEngine.Object;
    void OwnCleanup(Action cleanup);
}

/// <summary>Platform adapter contract exposed only to products requiring platform services.</summary>
public interface IClientGamePlatformServices
{
    string PlatformId { get; }
    bool IsAvailable { get; }
    string Language { get; }
    event Action<string> LanguageChanged;
    event Action<bool> PauseChanged;
    void NotifyGameReady();
    void TrackProductEvent(string eventName, string detail = null);
    void SetGameplayActive(bool active);
    void RequestAuthorization(Action<PlatformAuthorizationResult> completed);
    PlatformPurchaseResult RequestPurchase(string productId);
    float GetAdCooldownSeconds(PlatformAdPlacement placement);
    bool IsAdReady(PlatformAdPlacement placement);
    void ShowAd(PlatformAdPlacement placement, string placementId, Action<PlatformAdResult> completed);
}

/// <summary>Namespaced cloud-backed preferences, available only to opted-in products.</summary>
public interface IClientGameCloudPreferences
{
    string Namespace { get; }
    bool HasKey(string key);
    int GetInt(string key, int fallback = 0);
    float GetFloat(string key, float fallback = 0f);
    string GetString(string key, string fallback = "");
    void SetInt(string key, int value);
    void SetFloat(string key, float value);
    void SetString(string key, string value);
    void DeleteKey(string key);
    void Save();
}

/// <summary>Disposes runtime allocations and subscriptions in reverse registration order.</summary>
public sealed class ClientGameResourceScope : MonoBehaviour, IClientGameResourceScope
{
    private readonly List<Action> cleanups = new List<Action>();
    private bool disposed;

    public T Own<T>(T disposable) where T : IDisposable
    {
        if (disposable == null) throw new ArgumentNullException(nameof(disposable));
        OwnCleanup(disposable.Dispose);
        return disposable;
    }

    public T OwnRuntimeObject<T>(T runtimeObject) where T : UnityEngine.Object
    {
        if (runtimeObject == null) throw new ArgumentNullException(nameof(runtimeObject));
        OwnCleanup(() =>
        {
            if (runtimeObject == null) return;
            if (Application.isPlaying) Destroy(runtimeObject);
            else DestroyImmediate(runtimeObject);
        });
        return runtimeObject;
    }

    public void OwnCleanup(Action cleanup)
    {
        if (cleanup == null) throw new ArgumentNullException(nameof(cleanup));
        if (disposed) throw new ObjectDisposedException(nameof(ClientGameResourceScope));
        cleanups.Add(cleanup);
    }

    public void DisposeAll()
    {
        if (disposed) return;
        disposed = true;
        for (int i = cleanups.Count - 1; i >= 0; i--)
        {
            try { cleanups[i](); }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }
        cleanups.Clear();
    }

    private void OnDestroy() => DisposeAll();
}

/// <summary>Runtime-owned shader overrides. Does not mutate shared Material assets.</summary>
public sealed class ClientGameVisualService : MonoBehaviour, IClientGameVisualService
{
    private sealed class PropertyBlockState
    {
        public readonly MaterialPropertyBlock Original = new MaterialPropertyBlock();
        public readonly MaterialPropertyBlock Working = new MaterialPropertyBlock();
    }

    private readonly Dictionary<Renderer, Dictionary<int, PropertyBlockState>> blocks =
        new Dictionary<Renderer, Dictionary<int, PropertyBlockState>>();
    private readonly Dictionary<string, int> propertyIds = new Dictionary<string, int>();
    private Transform owner;

    public void Initialize(Transform runtimeOwner) => owner = runtimeOwner;

    public void SetColor(Renderer renderer, string propertyName, Color value, int materialIndex = -1)
    {
        MaterialPropertyBlock block = GetBlock(renderer, propertyName, materialIndex);
        block.SetColor(PropertyId(propertyName), value);
        WriteBlock(renderer, block, materialIndex);
    }

    public void SetFloat(Renderer renderer, string propertyName, float value, int materialIndex = -1)
    {
        MaterialPropertyBlock block = GetBlock(renderer, propertyName, materialIndex);
        block.SetFloat(PropertyId(propertyName), value);
        WriteBlock(renderer, block, materialIndex);
    }

    public void SetVector(Renderer renderer, string propertyName, Vector4 value, int materialIndex = -1)
    {
        MaterialPropertyBlock block = GetBlock(renderer, propertyName, materialIndex);
        block.SetVector(PropertyId(propertyName), value);
        WriteBlock(renderer, block, materialIndex);
    }

    public void Restore(Renderer renderer)
    {
        if (ReferenceEquals(renderer, null) || !blocks.TryGetValue(renderer, out Dictionary<int, PropertyBlockState> perMaterial)) return;
        foreach (KeyValuePair<int, PropertyBlockState> entry in perMaterial)
            if (renderer != null) WriteBlock(renderer, entry.Value.Original, entry.Key);
        blocks.Remove(renderer);
    }

    public void RestoreAll()
    {
        foreach (KeyValuePair<Renderer, Dictionary<int, PropertyBlockState>> rendererEntry in blocks)
            if (rendererEntry.Key != null)
                foreach (KeyValuePair<int, PropertyBlockState> entry in rendererEntry.Value)
                    WriteBlock(rendererEntry.Key, entry.Value.Original, entry.Key);
        blocks.Clear();
    }

    private MaterialPropertyBlock GetBlock(Renderer renderer, string propertyName, int materialIndex)
    {
        if (renderer == null) throw new ArgumentNullException(nameof(renderer));
        if (string.IsNullOrWhiteSpace(propertyName)) throw new ArgumentException("Shader property name is required", nameof(propertyName));
        if (owner == null || (renderer.transform != owner && !renderer.transform.IsChildOf(owner)))
            throw new InvalidOperationException("Visual overrides are limited to renderers owned by this game runtime");
        if (materialIndex < -1 || materialIndex >= renderer.sharedMaterials.Length)
            throw new ArgumentOutOfRangeException(nameof(materialIndex));
        if (!blocks.TryGetValue(renderer, out Dictionary<int, PropertyBlockState> perMaterial))
        {
            perMaterial = new Dictionary<int, PropertyBlockState>();
            blocks.Add(renderer, perMaterial);
        }
        if (!perMaterial.TryGetValue(materialIndex, out PropertyBlockState state))
        {
            state = new PropertyBlockState();
            ReadBlock(renderer, state.Original, materialIndex);
            ReadBlock(renderer, state.Working, materialIndex);
            perMaterial.Add(materialIndex, state);
        }
        // Re-read the current block before each write so independent properties set by
        // other modules on the same runtime renderer remain intact.
        ReadBlock(renderer, state.Working, materialIndex);
        return state.Working;
    }

    private static void ReadBlock(Renderer renderer, MaterialPropertyBlock block, int materialIndex)
    {
        if (materialIndex < 0) renderer.GetPropertyBlock(block);
        else renderer.GetPropertyBlock(block, materialIndex);
    }

    private static void WriteBlock(Renderer renderer, MaterialPropertyBlock block, int materialIndex)
    {
        if (materialIndex < 0) renderer.SetPropertyBlock(block);
        else renderer.SetPropertyBlock(block, materialIndex);
    }

    private int PropertyId(string propertyName)
    {
        if (!propertyIds.TryGetValue(propertyName, out int id))
            propertyIds.Add(propertyName, id = Shader.PropertyToID(propertyName));
        return id;
    }

    private void OnDestroy() => RestoreAll();
}

/// <summary>Controls only Light components owned by this runtime and restores their authored state.</summary>
public sealed class ClientGameLightingService : MonoBehaviour, IClientGameLightingService
{
    private readonly Dictionary<Light, LightState> originalStates = new Dictionary<Light, LightState>();
    private Transform owner;

    private readonly struct LightState
    {
        public readonly bool Enabled;
        public readonly float Intensity;
        public readonly Color Color;
        public LightState(Light light)
        {
            Enabled = light.enabled;
            Intensity = light.intensity;
            Color = light.color;
        }
    }

    public void Initialize(Transform runtimeOwner) => owner = runtimeOwner;

    public void SetEnabled(Light light, bool enabled) => Capture(light).enabled = enabled;
    public void SetIntensity(Light light, float intensity) => Capture(light).intensity = Mathf.Max(0f, intensity);
    public void SetColor(Light light, Color color) => Capture(light).color = color;

    public void RestoreAll()
    {
        foreach (KeyValuePair<Light, LightState> entry in originalStates)
        {
            Light light = entry.Key;
            if (light == null) continue;
            light.enabled = entry.Value.Enabled;
            light.intensity = entry.Value.Intensity;
            light.color = entry.Value.Color;
        }
        originalStates.Clear();
    }

    private Light Capture(Light light)
    {
        if (light == null) throw new ArgumentNullException(nameof(light));
        if (owner == null || (light.transform != owner && !light.transform.IsChildOf(owner)))
            throw new InvalidOperationException("Lighting changes are limited to Light components owned by this game runtime");
        if (!originalStates.ContainsKey(light)) originalStates.Add(light, new LightState(light));
        return light;
    }

    private void OnDestroy() => RestoreAll();
}

/// <summary>Runtime-scoped short sound playback. Sources are parented to the runtime and die with it.</summary>
public sealed class ClientGameAudioService : MonoBehaviour, IClientGameAudioService
{
    private readonly List<AudioSource> worldSources = new List<AudioSource>();
    private AudioSource uiSource;
    private bool paused;

    public void PlayOneShot(AudioClip clip, Vector3 position, float volume = 1f, float spatialBlend = 1f)
    {
        if (paused || clip == null) return;
        AudioSource source = FindFreeSource();
        source.transform.position = position;
        source.spatialBlend = Mathf.Clamp01(spatialBlend);
        source.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    public void PlayUiOneShot(AudioClip clip, float volume = 1f)
    {
        if (paused || clip == null) return;
        if (uiSource == null) uiSource = CreateSource("UI Audio Source", false);
        uiSource.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    internal void SetPaused(bool value)
    {
        if (paused == value) return;
        paused = value;
        for (int i = 0; i < worldSources.Count; i++)
        {
            AudioSource source = worldSources[i];
            if (source == null) continue;
            if (paused) source.Pause();
            else source.UnPause();
        }
        if (uiSource != null)
        {
            if (paused) uiSource.Pause();
            else uiSource.UnPause();
        }
    }

    private AudioSource FindFreeSource()
    {
        for (int i = 0; i < worldSources.Count; i++)
            if (worldSources[i] != null && !worldSources[i].isPlaying) return worldSources[i];
        AudioSource source = CreateSource("World Audio Source " + worldSources.Count, true);
        worldSources.Add(source);
        return source;
    }

    private AudioSource CreateSource(string objectName, bool spatial)
    {
        var sourceObject = new GameObject(objectName);
        sourceObject.transform.SetParent(transform, false);
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = spatial ? 1f : 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 1f;
        source.maxDistance = 24f;
        return source;
    }
}

public interface IClientGameSaveStore
{
    string Namespace { get; }
    bool HasKey(string key);
    int GetInt(string key, int fallback = 0);
    float GetFloat(string key, float fallback = 0f);
    string GetString(string key, string fallback = "");
    void SetInt(string key, int value);
    void SetFloat(string key, float value);
    void SetString(string key, string value);
    void DeleteKey(string key);
    void Save();
}

/// <summary>Local PlayerPrefs store isolated by game product namespace.</summary>
public sealed class PlayerPrefsClientGameSaveStore : IClientGameSaveStore
{
    private readonly string prefix;
    public string Namespace { get; }

    public PlayerPrefsClientGameSaveStore(string saveNamespace)
    {
        Namespace = Sanitize(saveNamespace);
        prefix = "client_game_" + Namespace + ".";
    }

    public bool HasKey(string key) => PlayerPrefs.HasKey(Key(key));
    public int GetInt(string key, int fallback = 0) => PlayerPrefs.GetInt(Key(key), fallback);
    public float GetFloat(string key, float fallback = 0f) => PlayerPrefs.GetFloat(Key(key), fallback);
    public string GetString(string key, string fallback = "") => PlayerPrefs.GetString(Key(key), fallback);
    public void SetInt(string key, int value) => PlayerPrefs.SetInt(Key(key), value);
    public void SetFloat(string key, float value) => PlayerPrefs.SetFloat(Key(key), value);
    public void SetString(string key, string value) => PlayerPrefs.SetString(Key(key), value ?? string.Empty);
    public void DeleteKey(string key) => PlayerPrefs.DeleteKey(Key(key));
    public void Save() => PlayerPrefs.Save();

    private string Key(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Save key is required", nameof(key));
        return prefix + key.Trim();
    }

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "game";
        char[] chars = value.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';
        return new string(chars);
    }
}

/// <summary>Cloud preference adapter scoped to one product key namespace.</summary>
public sealed class ClientGameCloudPreferences : IClientGameCloudPreferences
{
    public string Namespace { get; }
    private readonly string prefix;

    public ClientGameCloudPreferences(string saveNamespace)
    {
        Namespace = string.IsNullOrWhiteSpace(saveNamespace) ? "game" : saveNamespace.Trim();
        char[] chars = Namespace.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';
        Namespace = new string(chars);
        prefix = "client_game_cloud_" + Namespace + ".";
    }

    public bool HasKey(string key) => ClientCloudPlayerPrefs.HasKey(Key(key));
    public int GetInt(string key, int fallback = 0) => ClientCloudPlayerPrefs.GetInt(Key(key), fallback);
    public float GetFloat(string key, float fallback = 0f) => ClientCloudPlayerPrefs.GetFloat(Key(key), fallback);
    public string GetString(string key, string fallback = "") => ClientCloudPlayerPrefs.GetString(Key(key), fallback);
    public void SetInt(string key, int value) { ClientCloudPlayerPrefs.SetInt(Key(key), value); Changed(); }
    public void SetFloat(string key, float value) { ClientCloudPlayerPrefs.SetFloat(Key(key), value); Changed(); }
    public void SetString(string key, string value) { ClientCloudPlayerPrefs.SetString(Key(key), value ?? string.Empty); Changed(); }
    public void DeleteKey(string key) { ClientCloudPlayerPrefs.DeleteKey(Key(key)); Changed(); }
    public void Save() { ClientCloudPlayerPrefs.Save(); ClientCloudPreferences.PreferencesChanged(); }

    private string Key(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Cloud preference key is required", nameof(key));
        return prefix + key.Trim();
    }

    private static void Changed()
    {
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();
    }
}

public interface IClientGamePausePolicy
{
    bool TickWhilePaused { get; }
}
