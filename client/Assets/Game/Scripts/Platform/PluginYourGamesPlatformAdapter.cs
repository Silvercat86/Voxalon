using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>Exact reflection boundary for the PluginYG2 API installed with this project.</summary>
public sealed class PluginYourGamesPlatformAdapter : MonoBehaviour, IPlatformAdapter
{
    private PluginYGAdapterAudit audit;
    private FieldInfo pauseEventField;
    private Action<bool> pauseHandler;
    private Action<PlatformAdResult> rewardedCompleted;
    private FieldInfo rewardedField;
    private Action<string> rewardedHandler;
    private FieldInfo rewardedErrorField;
    private Action rewardedErrorHandler;
    private bool gameReadyRequested;
    private bool gameReadySent;
    private bool hasGameplayState;
    private bool requestedGameplayActive;
    private bool gameplayStateSent;
    private bool sentGameplayActive;
    private FieldInfo languageField;
    private FieldInfo languageEventField;
    private Action<string> languageHandler;
    private string lastLanguage;
    private readonly Queue<(string name, string detail)> pendingProductEvents = new Queue<(string, string)>();
    private bool reportedMissingMetricaMethod;

    public string PlatformId => "yandex-games";
    public bool IsAvailable => !IsLocalWebGlPreview() && Audit.HasCoreContract && ReadSdkReady();
    public string Language => ReadLanguage();
    public PluginYGAdapterAudit Audit => audit ?? (audit = PluginYGAdapterAudit.Inspect());
    public event Action<bool> PauseChanged;
    public event Action<string> LanguageChanged;

    private void Awake()
    {
        audit = PluginYGAdapterAudit.Inspect();
        if (!audit.HasCoreContract)
        {
            Debug.LogWarning("PluginYG2 platform adapter is unavailable: " + audit.Summary);
            return;
        }

        pauseEventField = audit.PauseEvent;
        pauseHandler = OnPluginPauseChanged;
        pauseEventField.SetValue(null, Delegate.Combine(pauseEventField.GetValue(null) as Delegate, pauseHandler));
        languageField = audit.PluginType.GetField("lang", BindingFlags.Public | BindingFlags.Static);
        languageEventField = audit.PluginType.GetField("onSwitchLang", BindingFlags.Public | BindingFlags.Static);
        if (languageEventField?.FieldType == typeof(Action<string>))
        {
            languageHandler = OnPluginLanguageChanged;
            languageEventField.SetValue(null, Delegate.Combine(languageEventField.GetValue(null) as Delegate, languageHandler));
        }
        lastLanguage = ReadLanguage();
        if (!audit.SupportsAuthorization)
            Debug.Log("PluginYG2 authorization module is not installed; guest identity remains the supported path.");
        if (!audit.SupportsInterstitial || !audit.SupportsRewarded)
            Debug.Log("PluginYG2 optional advertising modules are not installed; ads are unavailable by design.");
    }

    private void OnDestroy()
    {
        if (pauseEventField != null && pauseHandler != null)
            pauseEventField.SetValue(null, Delegate.Remove(pauseEventField.GetValue(null) as Delegate, pauseHandler));
        if (languageEventField != null && languageHandler != null)
            languageEventField.SetValue(null, Delegate.Remove(languageEventField.GetValue(null) as Delegate, languageHandler));
        ClearRewardedCallbacks();
    }

    public void NotifyGameReady()
    {
        gameReadyRequested = true;
        FlushLifecycleWhenReady();
    }

    public void TrackProductEvent(string eventName, string detail = null)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (string.IsNullOrWhiteSpace(eventName)) return;
        if (!IsAvailable)
        {
            if (pendingProductEvents.Count < 64) pendingProductEvents.Enqueue((eventName, detail));
            return;
        }
        try
        {
            MethodInfo send = Audit.PluginType.GetMethod("MetricaSend", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(string), typeof(Dictionary<string, string>) }, null);
            if (send == null)
            {
                if (!reportedMissingMetricaMethod)
                {
                    Debug.LogError("PluginYG2 MetricaSend(string, Dictionary<string, string>) is unavailable; product events are not being sent.");
                    reportedMissingMetricaMethod = true;
                }
                return;
            }
            var parameters = new Dictionary<string, string>
            {
                ["client_build"] = ServerCompatibility.ClientVersion,
                ["platform"] = PlatformId,
                ["device_type"] = SystemInfo.deviceType.ToString().ToLowerInvariant(),
                ["language"] = Language
            };
            if (!string.IsNullOrEmpty(detail)) parameters["step_id"] = detail;
            send.Invoke(null, new object[] { eventName, parameters });
        }
        catch (Exception exception) { Debug.LogWarning("Product analytics unavailable: " + exception.Message); }
#endif
    }

    public void SetGameplayActive(bool active)
    {
        requestedGameplayActive = active;
        hasGameplayState = true;
        FlushLifecycleWhenReady();
    }

    private void Update()
    {
        FlushLifecycleWhenReady();
        if (IsAvailable)
            while (pendingProductEvents.Count > 0)
            {
                var pending = pendingProductEvents.Dequeue();
                TrackProductEvent(pending.name, pending.detail);
            }
        string current = ReadLanguage();
        if (current != lastLanguage) OnPluginLanguageChanged(current);
    }

    private string ReadLanguage()
    {
        try
        {
            string value = languageField?.GetValue(null) as string;
            return string.IsNullOrWhiteSpace(value)
                ? (Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en") : value;
        }
        catch { return "en"; }
    }

    private void OnPluginLanguageChanged(string value)
    {
        lastLanguage = value;
        LanguageChanged?.Invoke(value);
    }

    /// <summary>Defers JavaScript bridge calls until PluginYG has initialized its SDK.</summary>
    private void FlushLifecycleWhenReady()
    {
        if (!IsAvailable) return;

        if (gameReadyRequested && !gameReadySent)
        {
            if (!InvokeRequired(Audit.GameReadyMethod, "GameReadyAPI")) return;
            gameReadySent = true;
            TrackProductEvent("game_ready");
        }

        if (!gameReadySent || !hasGameplayState || (gameplayStateSent && sentGameplayActive == requestedGameplayActive))
            return;

        // PluginYG2 declares GameplayStart/Stop(bool useSaveGameplayState = false).
        // Passing true during initial startup silently suppresses GameplayStart because no
        // saved state exists yet, so the explicit lifecycle transition must use false.
        if (!InvokeRequired(requestedGameplayActive ? Audit.GameplayStartMethod : Audit.GameplayStopMethod,
                requestedGameplayActive ? "GameplayStart" : "GameplayStop", false)) return;
        gameplayStateSent = true;
        sentGameplayActive = requestedGameplayActive;
    }

    public void RequestAuthorization(Action<PlatformAuthorizationResult> completed)
    {
        if (!Audit.SupportsAuthorization)
        {
            completed?.Invoke(PlatformAuthorizationResult.Unavailable);
            return;
        }

        completed?.Invoke(InvokeOptional(Audit.AuthorizationMethod, "OpenAuthDialog")
            ? PlatformAuthorizationResult.RequestOpened
            : PlatformAuthorizationResult.Failed);
    }

    public PlatformPurchaseResult RequestPurchase(string productId)
    {
        if (string.IsNullOrWhiteSpace(productId) || !Audit.SupportsPayments || !IsAvailable)
            return PlatformPurchaseResult.Unavailable;
        return InvokeOptional(Audit.PurchaseMethod, "BuyPayments", productId)
            ? PlatformPurchaseResult.Requested
            : PlatformPurchaseResult.Failed;
    }

    public float GetAdCooldownSeconds(PlatformAdPlacement placement)
    {
        if (placement != PlatformAdPlacement.Interstitial || Audit.InterstitialCooldownProperty == null)
            return 0f;
        try { return Mathf.Max(0f, (int)Audit.InterstitialCooldownProperty.GetValue(null)); }
        catch (Exception exception)
        {
            Debug.LogWarning("PluginYG2 interstitial cooldown read failed: " + exception.Message);
            return 0f;
        }
    }

    public bool IsAdReady(PlatformAdPlacement placement)
    {
        if (placement != PlatformAdPlacement.Interstitial || Audit.InterstitialReadyProperty == null)
            return false;
        try { return (bool)Audit.InterstitialReadyProperty.GetValue(null); }
        catch (Exception exception)
        {
            Debug.LogWarning("PluginYG2 interstitial readiness read failed: " + exception.Message);
            return false;
        }
    }

    public void ShowAd(PlatformAdPlacement placement, string placementId, Action<PlatformAdResult> completed)
    {
        if (placement == PlatformAdPlacement.Interstitial)
        {
            completed?.Invoke(InvokeOptional(Audit.InterstitialMethod, "InterstitialAdvShow")
                ? PlatformAdResult.Requested
                : PlatformAdResult.Unavailable);
            return;
        }

        if (!Audit.SupportsRewarded)
        {
            completed?.Invoke(PlatformAdResult.Unavailable);
            return;
        }

        ClearRewardedCallbacks();
        rewardedCompleted = completed;
        rewardedField = Audit.RewardedEvent;
        rewardedHandler = OnRewarded;
        rewardedField.SetValue(null, Delegate.Combine(rewardedField.GetValue(null) as Delegate, rewardedHandler));
        rewardedErrorField = Audit.RewardedErrorEvent;
        rewardedErrorHandler = OnRewardedError;
        rewardedErrorField.SetValue(null, Delegate.Combine(rewardedErrorField.GetValue(null) as Delegate, rewardedErrorHandler));
        if (!InvokeOptional(Audit.RewardedMethod, "RewardedAdvShow", placementId ?? string.Empty))
            CompleteRewarded(PlatformAdResult.Failed);
    }

    private void OnPluginPauseChanged(bool paused) => PauseChanged?.Invoke(paused);
    private void OnRewarded(string _) => CompleteRewarded(PlatformAdResult.RewardGranted);
    private void OnRewardedError() => CompleteRewarded(PlatformAdResult.Failed);

    private void CompleteRewarded(PlatformAdResult result)
    {
        Action<PlatformAdResult> completed = rewardedCompleted;
        ClearRewardedCallbacks();
        completed?.Invoke(result);
    }

    private void ClearRewardedCallbacks()
    {
        if (rewardedField != null && rewardedHandler != null)
            rewardedField.SetValue(null, Delegate.Remove(rewardedField.GetValue(null) as Delegate, rewardedHandler));
        if (rewardedErrorField != null && rewardedErrorHandler != null)
            rewardedErrorField.SetValue(null, Delegate.Remove(rewardedErrorField.GetValue(null) as Delegate, rewardedErrorHandler));
        rewardedField = null;
        rewardedHandler = null;
        rewardedErrorField = null;
        rewardedErrorHandler = null;
        rewardedCompleted = null;
    }

    private bool ReadSdkReady()
    {
        try { return (bool)Audit.SdkReadyProperty.GetValue(null); }
        catch (Exception exception) { Debug.LogWarning("PluginYG2 isSDKEnabled read failed: " + exception.Message); return false; }
    }

    // The local WebGL server does not provide the Yandex JavaScript bridge. Its SDK stub can still
    // report ready, after which GameReadyAPI throws from the native bridge and aborts startup.
    private static bool IsLocalWebGlPreview()
    {
        if (Application.platform != RuntimePlatform.WebGLPlayer ||
            !Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out Uri page))
            return false;
        return string.Equals(page.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               page.Host == "127.0.0.1" || page.Host == "::1";
    }

    private bool InvokeRequired(MethodInfo method, string operation, params object[] arguments)
    {
        if (InvokeOptional(method, operation, arguments)) return true;
        Debug.LogError("PluginYG2 contract failed for required " + operation + ": " + Audit.Summary);
        return false;
    }

    private bool InvokeOptional(MethodInfo method, string operation, params object[] arguments)
    {
        if (method == null)
        {
            Debug.LogWarning("PluginYG2 " + operation + " is unavailable in this installed module set.");
            return false;
        }
        try { method.Invoke(null, arguments); return true; }
        catch (Exception exception) { Debug.LogWarning("PluginYG2 " + operation + " failed: " + exception.Message); return false; }
    }
}

/// <summary>Reflection audit for PluginYG2 v2.0092 signatures; exposed for EditMode diagnostics.</summary>
public sealed class PluginYGAdapterAudit
{
    private const BindingFlags StaticPublic = BindingFlags.Public | BindingFlags.Static;
    public Type PluginType { get; private set; }
    public PropertyInfo SdkReadyProperty { get; private set; }
    public MethodInfo GameReadyMethod { get; private set; }
    public MethodInfo GameplayStartMethod { get; private set; }
    public MethodInfo GameplayStopMethod { get; private set; }
    public FieldInfo PauseEvent { get; private set; }
    public MethodInfo AuthorizationMethod { get; private set; }
    public MethodInfo InterstitialMethod { get; private set; }
    public PropertyInfo InterstitialCooldownProperty { get; private set; }
    public PropertyInfo InterstitialReadyProperty { get; private set; }
    public MethodInfo RewardedMethod { get; private set; }
    public FieldInfo RewardedEvent { get; private set; }
    public FieldInfo RewardedErrorEvent { get; private set; }
    public MethodInfo PurchaseMethod { get; private set; }

    public bool HasCoreContract => PluginType != null && SdkReadyProperty != null && GameReadyMethod != null &&
                                   GameplayStartMethod != null && GameplayStopMethod != null && PauseEvent != null;
    public bool SupportsAuthorization => AuthorizationMethod != null;
    public bool SupportsInterstitial => InterstitialMethod != null;
    public bool SupportsRewarded => RewardedMethod != null && RewardedEvent != null && RewardedErrorEvent != null;
    public bool SupportsPayments => PurchaseMethod != null;
    public string Summary { get; private set; }

    public static PluginYGAdapterAudit Inspect()
    {
        var result = new PluginYGAdapterAudit();
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            result.PluginType = assembly.GetType("YG.YG2");
            if (result.PluginType != null) break;
        }
        if (result.PluginType == null)
        {
            result.Summary = "YG.YG2 type not found";
            return result;
        }

        result.SdkReadyProperty = result.PluginType.GetProperty("isSDKEnabled", StaticPublic);
        if (result.SdkReadyProperty?.PropertyType != typeof(bool)) result.SdkReadyProperty = null;
        result.GameReadyMethod = FindMethod(result.PluginType, "GameReadyAPI");
        result.GameplayStartMethod = FindMethod(result.PluginType, "GameplayStart", typeof(bool));
        result.GameplayStopMethod = FindMethod(result.PluginType, "GameplayStop", typeof(bool));
        result.PauseEvent = FindField(result.PluginType, "onPauseGame", typeof(Action<bool>));
        result.AuthorizationMethod = FindMethod(result.PluginType, "OpenAuthDialog");
        result.InterstitialMethod = FindMethod(result.PluginType, "InterstitialAdvShow");
        result.InterstitialCooldownProperty = result.PluginType.GetProperty("interAdvInterval", StaticPublic);
        if (result.InterstitialCooldownProperty?.PropertyType != typeof(int)) result.InterstitialCooldownProperty = null;
        result.InterstitialReadyProperty = result.PluginType.GetProperty("isTimerAdvCompleted", StaticPublic);
        if (result.InterstitialReadyProperty?.PropertyType != typeof(bool)) result.InterstitialReadyProperty = null;
        result.RewardedMethod = FindMethod(result.PluginType, "RewardedAdvShow", typeof(string));
        result.RewardedEvent = FindField(result.PluginType, "onRewardAdv", typeof(Action<string>));
        result.RewardedErrorEvent = FindField(result.PluginType, "onErrorRewardedAdv", typeof(Action));
        result.PurchaseMethod = FindMethod(result.PluginType, "BuyPayments", typeof(string));
        result.Summary = result.HasCoreContract
            ? "core PluginYG2 contract verified" : "invalid PluginYG2 core signature";
        return result;
    }

    private static MethodInfo FindMethod(Type type, string name, params Type[] parameters) =>
        type.GetMethod(name, StaticPublic, null, parameters, null);

    private static FieldInfo FindField(Type type, string name, Type expectedType)
    {
        FieldInfo field = type.GetField(name, StaticPublic);
        return field?.FieldType == expectedType ? field : null;
    }
}
