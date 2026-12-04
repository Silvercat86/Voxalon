using UnityEngine;

[System.Flags]
public enum ClientGameCapability
{
    None = 0,
    CloudPreferences = 1 << 0,
    PlatformServices = 1 << 1
}

/// <summary>
/// Client-side runtime composition used by a game product's runtime package. The prefab
/// is instantiated by the shared bootstrap, so it is not serialized into the bootstrap scene.
/// </summary>
[CreateAssetMenu(menuName = "Game/Client Runtime Definition")]
public sealed class ClientGameDefinition : ScriptableObject
{
    [SerializeField] private string displayName;
    [SerializeField] private GameObject runtimePrefab;
    [SerializeField] private ClientGameInputProfile inputProfile;
    [SerializeField] private ClientGameUiThemeDefinition uiTheme;
    [SerializeField] private ClientGameCapability requiredCapabilities = ClientGameCapability.None;
    [SerializeField, TextArea] private string desktopControlsHint;
    [SerializeField, TextArea] private string touchControlsHint;

    public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    public GameObject RuntimePrefab => runtimePrefab;
    public ClientGameInputProfile InputProfile => inputProfile;
    public ClientGameUiThemeDefinition UiTheme => uiTheme;
    public ClientGameCapability RequiredCapabilities => requiredCapabilities;
    public string ControlsHint(bool touchControls)
        => touchControls && !string.IsNullOrWhiteSpace(touchControlsHint)
            ? touchControlsHint
            : desktopControlsHint;
}
