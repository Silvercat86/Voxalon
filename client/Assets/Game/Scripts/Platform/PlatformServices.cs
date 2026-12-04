using System;
using UnityEngine;

public enum PlatformAdPlacement
{
    Interstitial,
    Rewarded
}

public enum PlatformAdResult
{
    Requested,
    RewardGranted,
    Unavailable,
    Failed
}

public enum PlatformAuthorizationResult
{
    Authorized,
    RequestOpened,
    Unavailable,
    Failed
}

public enum PlatformPurchaseResult
{
    Requested,
    Unavailable,
    Failed
}

// This is the only contract gameplay-facing code may use for platform SDKs.
// SDK-specific adapters belong in this folder and may be replaced per platform/build.
public interface IPlatformAdapter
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

[DefaultExecutionOrder(-9000)]
public sealed class PlatformServices : MonoBehaviour, IClientGamePlatformServices
{
    private IPlatformAdapter adapter = NullPlatformAdapter.Instance;
    private SelfHostedProductAnalytics selfHostedAnalytics;

    public string PlatformId => adapter.PlatformId;
    public bool IsAvailable => adapter.IsAvailable;
    public bool HasAdapter => !(adapter is NullPlatformAdapter);
    public string Language => adapter.Language;
    public event Action<string> LanguageChanged;
    public event Action<bool> PauseChanged;

    private void Awake()
    {
        foreach (MonoBehaviour component in GetComponents<MonoBehaviour>())
        {
            if (component is IPlatformAdapter candidate)
            {
                SelectAdapter(candidate);
                break;
            }
        }
    }

    public void SelectAdapter(IPlatformAdapter candidate)
    {
        if (candidate == null || ReferenceEquals(adapter, candidate))
            return;

        adapter.PauseChanged -= OnAdapterPauseChanged;
        adapter.LanguageChanged -= OnAdapterLanguageChanged;
        adapter = candidate;
        adapter.PauseChanged += OnAdapterPauseChanged;
        adapter.LanguageChanged += OnAdapterLanguageChanged;
        OnAdapterLanguageChanged(adapter.Language);
    }

    public void NotifyGameReady()
    {
        selfHostedAnalytics?.Record("game_ready", null);
        adapter.NotifyGameReady();
    }
    public void ConfigureSelfHostedAnalytics(string identityBaseUrl)
    {
        selfHostedAnalytics = GetComponent<SelfHostedProductAnalytics>();
        if (selfHostedAnalytics == null) selfHostedAnalytics = gameObject.AddComponent<SelfHostedProductAnalytics>();
        selfHostedAnalytics.Configure(identityBaseUrl, this);
    }
    public void TrackProductEvent(string eventName, string detail = null)
    {
        selfHostedAnalytics?.Record(eventName, detail);
        adapter.TrackProductEvent(eventName, detail);
    }
    public void BeginAnalyticsAttempt() => selfHostedAnalytics?.BeginAttempt();
    public void EnsureAnalyticsAttempt() => selfHostedAnalytics?.EnsureAttempt();
    public string AnalyticsInstallationId => selfHostedAnalytics?.InstallationId ?? string.Empty;
    public string AnalyticsLaunchId => selfHostedAnalytics?.LaunchId ?? string.Empty;
    public string AnalyticsAttemptId => selfHostedAnalytics?.AttemptId ?? string.Empty;
    public void SetGameplayActive(bool active) => adapter.SetGameplayActive(active);
    public void RequestAuthorization(Action<PlatformAuthorizationResult> completed) => adapter.RequestAuthorization(completed);
    public PlatformPurchaseResult RequestPurchase(string productId) => adapter.RequestPurchase(productId);
    public float GetAdCooldownSeconds(PlatformAdPlacement placement) => adapter.GetAdCooldownSeconds(placement);
    public bool IsAdReady(PlatformAdPlacement placement) => adapter.IsAdReady(placement);
    public void ShowAd(PlatformAdPlacement placement, string placementId, Action<PlatformAdResult> completed) =>
        adapter.ShowAd(placement, placementId, completed);

    private void OnDestroy()
    {
        adapter.PauseChanged -= OnAdapterPauseChanged;
        adapter.LanguageChanged -= OnAdapterLanguageChanged;
    }

    private void OnAdapterPauseChanged(bool paused) => PauseChanged?.Invoke(paused);
    private void OnAdapterLanguageChanged(string language) => LanguageChanged?.Invoke(language);

    private sealed class NullPlatformAdapter : IPlatformAdapter
    {
        public static readonly NullPlatformAdapter Instance = new NullPlatformAdapter();
        public string PlatformId => "none";
        public bool IsAvailable => false;
        public string Language => Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en";
        public event Action<string> LanguageChanged { add { } remove { } }
        public event Action<bool> PauseChanged { add { } remove { } }
        public void NotifyGameReady() { }
        public void TrackProductEvent(string eventName, string detail = null) { }
        public void SetGameplayActive(bool active) { }
        public void RequestAuthorization(Action<PlatformAuthorizationResult> completed) =>
            completed?.Invoke(PlatformAuthorizationResult.Unavailable);
        public PlatformPurchaseResult RequestPurchase(string productId) => PlatformPurchaseResult.Unavailable;
        public float GetAdCooldownSeconds(PlatformAdPlacement placement) => 0f;
        public bool IsAdReady(PlatformAdPlacement placement) => false;
        public void ShowAd(PlatformAdPlacement placement, string placementId, Action<PlatformAdResult> completed) =>
            completed?.Invoke(PlatformAdResult.Unavailable);
    }
}
