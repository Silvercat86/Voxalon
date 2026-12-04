using UnityEngine;

/// <summary>
/// Requests an interstitial after each PluginYG interstitial cooldown while an offline
/// session is actively playable. The platform SDK remains responsible for enforcing its
/// own availability and deciding whether the requested advertisement is actually shown.
/// </summary>
public sealed class OfflineInterstitialAdScheduler : MonoBehaviour
{
    // Fallback if a non-PluginYG adapter cannot expose its configured cooldown.
    public const float DefaultIntervalSeconds = 60f;

    private OfflineInterstitialAdCadence cadence;
    private PlatformServices platformServices;
    private bool platformPaused;
    private bool waitingForPlatformCooldown;
    private bool requestInFlight;

    public void Initialize(PlatformServices source)
    {
        if (platformServices == source)
            return;

        if (platformServices != null)
            platformServices.PauseChanged -= OnPlatformPauseChanged;

        platformServices = source ?? throw new System.ArgumentNullException(nameof(source));
        platformServices.PauseChanged += OnPlatformPauseChanged;
        float cooldown = platformServices.GetAdCooldownSeconds(PlatformAdPlacement.Interstitial);
        cadence = new OfflineInterstitialAdCadence(cooldown > 0f ? cooldown : DefaultIntervalSeconds);
    }

    private void Update()
    {
        if (platformServices == null || cadence == null || platformPaused || requestInFlight || !platformServices.IsAvailable)
            return;

        if (!waitingForPlatformCooldown)
        {
            if (!cadence.Advance(Time.unscaledDeltaTime))
                return;
            waitingForPlatformCooldown = true;
        }

        // The SDK's timer can start later than this gameplay timer (for example while the
        // initial scene is still loading). Never make an early call that only produces the
        // PluginYG "advertisement will be available" warning.
        if (!platformServices.IsAdReady(PlatformAdPlacement.Interstitial))
            return;

        waitingForPlatformCooldown = false;
        requestInFlight = true;
        platformServices.TrackProductEvent("ad_offline_requested");
        platformServices.ShowAd(PlatformAdPlacement.Interstitial, "offline-cooldown", OnAdCompleted);
    }

    private void OnDestroy()
    {
        if (platformServices != null)
            platformServices.PauseChanged -= OnPlatformPauseChanged;
    }

    private void OnPlatformPauseChanged(bool paused) => platformPaused = paused;

    private void OnAdCompleted(PlatformAdResult result)
    {
        requestInFlight = false;
        platformServices?.TrackProductEvent(result == PlatformAdResult.Requested
            ? "ad_offline_accepted" : "ad_offline_failed");
        if (result != PlatformAdResult.Requested)
            Debug.LogWarning("Offline interstitial request was not accepted: " + result);
    }
}

/// <summary>Small engine-independent cadence state, kept public for deterministic EditMode coverage.</summary>
public sealed class OfflineInterstitialAdCadence
{
    private readonly float intervalSeconds;
    private float elapsedActiveSeconds;

    public float ElapsedActiveSeconds => elapsedActiveSeconds;

    public OfflineInterstitialAdCadence(float intervalSeconds)
    {
        if (intervalSeconds <= 0f)
            throw new System.ArgumentOutOfRangeException(nameof(intervalSeconds));
        this.intervalSeconds = intervalSeconds;
    }

    // Returns true at most once per frame, preventing a long stalled frame from creating
    // a burst of successive advertisement requests.
    public bool Advance(float activeSeconds)
    {
        if (activeSeconds <= 0f)
            return false;

        elapsedActiveSeconds += activeSeconds;
        if (elapsedActiveSeconds < intervalSeconds)
            return false;

        elapsedActiveSeconds = 0f;
        return true;
    }
}
