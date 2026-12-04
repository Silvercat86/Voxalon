using UnityEngine;

/// <summary>
/// Development-only manual trigger for validating the platform rewarded-ad flow.
/// It deliberately owns no reward and never calls gameplay, inventory, or network code.
/// </summary>
public sealed class RewardedAdTestInput : MonoBehaviour
{
#if (UNITY_EDITOR || DEVELOPMENT_BUILD) && (UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE)
    private PlatformServices platformServices;
    private PlayerInputReader input;
    private OnlineAdController onlineAds;
    private bool requestInFlight;

    public void Initialize(PlatformServices source, PlayerInputReader inputReader, OnlineAdController onlineController = null)
    {
        platformServices = source ?? throw new System.ArgumentNullException(nameof(source));
        input = inputReader ?? throw new System.ArgumentNullException(nameof(inputReader));
        onlineAds = onlineController;
    }

    private void Update()
    {
        if (!Input.GetKeyDown(KeyCode.O) || requestInFlight || platformServices == null || input == null ||
            !input.GameplayEnabled)
            return;

        if (onlineAds != null)
        {
            onlineAds.RequestTestRewardedAd();
            return;
        }
        requestInFlight = true;
        Debug.Log("Requesting development rewarded ad from O key; no reward is configured.");
        platformServices.ShowAd(PlatformAdPlacement.Rewarded, "development-o-key", OnAdCompleted);
    }

    private void OnAdCompleted(PlatformAdResult result)
    {
        requestInFlight = false;
        switch (result)
        {
            case PlatformAdResult.RewardGranted:
                Debug.Log("Development rewarded ad completed; no game reward was granted.");
                break;
            case PlatformAdResult.Unavailable:
            case PlatformAdResult.Failed:
                Debug.LogWarning("Development rewarded ad was not completed: " + result);
                break;
        }
    }
#elif UNITY_EDITOR || DEVELOPMENT_BUILD
    private PlatformServices platformServices;
    private PlayerInputReader input;
    private bool requestInFlight;

    public void Initialize(PlatformServices source, PlayerInputReader inputReader)
    {
        platformServices = source;
        input = inputReader;
    }

    private void Update()
    {
        if (!Input.GetKeyDown(KeyCode.O) || requestInFlight || platformServices == null || input == null ||
            !input.GameplayEnabled) return;
        requestInFlight = true;
        platformServices.ShowAd(PlatformAdPlacement.Rewarded, "development-o-key", _ => requestInFlight = false);
    }
#else
    // Retain the type for scene/bootstrap source compatibility without shipping a keybind.
    public void Initialize(PlatformServices source, PlayerInputReader inputReader) { }
#endif
}
