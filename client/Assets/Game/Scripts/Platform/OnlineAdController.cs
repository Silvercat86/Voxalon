#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using UnityEngine;

/// <summary>Displays ads only after an online server offer and reports the playback window.</summary>
public sealed class OnlineAdController : MonoBehaviour
{
    private NetworkManager network;
    private PlatformServices platform;
    private UIController ui;
    private string activeId;
    private string activePlacement;
    private bool sawPlatformPause;
    private float startedAt;

    public void Initialize(NetworkManager source, PlatformServices services, UIController uiController)
    {
        if (network == source && ui == uiController) return;
        if (network != null) network.AdOfferReceived -= OnOffer;
        if (network != null) network.SessionInterrupted -= OnSessionInterrupted;
        if (platform != null) platform.PauseChanged -= OnPlatformPauseChanged;
        if (ui != null) ui.UserServerWindowOpened -= OnUserServerWindowOpened;
        network = source;
        platform = services;
        ui = uiController;
        network.AdOfferReceived += OnOffer;
        network.SessionInterrupted += OnSessionInterrupted;
        platform.PauseChanged += OnPlatformPauseChanged;
        ui.UserServerWindowOpened += OnUserServerWindowOpened;
    }

    private void OnUserServerWindowOpened(string windowId, string openId)
    {
        network?.SendUiOpened(windowId, openId);
    }

    public void RequestTestRewardedAd()
    {
        if (network != null && network.IsSessionReady && activeId == null)
            network.SendAdMessage("rewarded_ad_request", null, "development-o-key");
    }

    private void OnOffer(JsonWelcomePayload offer)
    {
        if (offer == null || string.IsNullOrEmpty(offer.id) || activeId != null ||
            (offer.placement != "interstitial" && offer.placement != "rewarded")) return;
        platform?.TrackProductEvent("ad_offer_received", offer.placement);
        PlatformAdPlacement placement = offer.placement == "rewarded"
            ? PlatformAdPlacement.Rewarded : PlatformAdPlacement.Interstitial;
        if (network == null || !network.IsSessionReady || platform == null || !platform.IsAvailable ||
            (placement == PlatformAdPlacement.Interstitial &&
             (ui == null || !ui.IsCurrentUserOpenedWindow(offer.windowId, offer.openId, 1.75f))) ||
            (placement == PlatformAdPlacement.Interstitial && !platform.IsAdReady(placement)))
        {
            platform?.TrackProductEvent("ad_unavailable", offer.placement);
            network?.SendAdMessage("ad_finished", offer.id, result: "unavailable");
            return;
        }
        activeId = offer.id;
        activePlacement = offer.placement;
        sawPlatformPause = false;
        startedAt = Time.realtimeSinceStartup;
        network.SetAdPlaybackActive(true);
        network.SendAdMessage("ad_started", activeId);
        platform.TrackProductEvent("ad_started", activePlacement);
        platform.ShowAd(placement, offer.placementId, OnAdResult);
    }

    private void OnAdResult(PlatformAdResult result)
    {
        if (activeId == null) return;
        if (result == PlatformAdResult.Unavailable || result == PlatformAdResult.Failed)
            Finish(result == PlatformAdResult.Unavailable ? "unavailable" : "failed");
        else if (activePlacement == "rewarded" && result == PlatformAdResult.RewardGranted)
            Finish("completed");
        // Interstitial's Requested callback only confirms that the SDK accepted the call.
        // The platform pause lifecycle marks the actual end of the full-screen ad.
    }

    private void OnPlatformPauseChanged(bool paused)
    {
        if (activeId == null) return;
        if (paused) sawPlatformPause = true;
        else if (sawPlatformPause && activePlacement == "interstitial") Finish("completed");
    }

    private void Update()
    {
        if (activeId == null) return;
        float elapsed = Time.realtimeSinceStartup - startedAt;
        if (elapsed >= 120f || (activePlacement == "interstitial" && !sawPlatformPause && elapsed >= 10f))
            Finish("failed");
    }

    private void Finish(string result)
    {
        if (activeId == null) return;
        string id = activeId;
        platform?.TrackProductEvent("ad_" + result, activePlacement);
        activeId = null;
        activePlacement = null;
        network?.SendAdMessage("ad_finished", id, result: result);
        network?.SetAdPlaybackActive(false);
    }

    private void OnSessionInterrupted()
    {
        activeId = null;
        activePlacement = null;
        network?.SetAdPlaybackActive(false);
    }

    private void OnDestroy()
    {
        if (network != null) network.AdOfferReceived -= OnOffer;
        if (network != null) network.SessionInterrupted -= OnSessionInterrupted;
        if (platform != null) platform.PauseChanged -= OnPlatformPauseChanged;
        if (ui != null) ui.UserServerWindowOpened -= OnUserServerWindowOpened;
        OnSessionInterrupted();
    }
}
#endif
