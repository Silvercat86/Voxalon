using System;
using UnityEngine;

/// <summary>
/// Bridges the platform language into the game's localization layer.
/// Runtime text comes from GameLocalization and server-supplied ru/en values;
/// Unity Localization and Addressables are intentionally not initialized here.
/// </summary>
[DefaultExecutionOrder(-11000)]
public sealed class PlatformLanguageBridge : MonoBehaviour
{
    public const string UserLanguagePreferenceKey = "voxalon.language.user-selected";

    private string requestedLanguage;
    private string platformLanguage;
    private bool hasUserSelectedLanguage;

    private void Awake()
    {
        requestedLanguage = Normalize(Application.systemLanguage.ToString());
        hasUserSelectedLanguage = ClientCloudPlayerPrefs.HasKey(UserLanguagePreferenceKey);
        if (hasUserSelectedLanguage)
            requestedLanguage = Normalize(ClientCloudPlayerPrefs.GetString(UserLanguagePreferenceKey));

        GameLocalization.Attach(() => requestedLanguage, SetSelectedLanguage);
    }

    public void SetPlatformLanguage(string languageCode)
    {
        platformLanguage = Normalize(languageCode);
        // A platform language change initializes the first-run choice. A saved
        // user choice takes priority on this and every later launch.
        if (hasUserSelectedLanguage) return;

        string nextLanguage = Normalize(languageCode);
        if (requestedLanguage == nextLanguage) return;
        requestedLanguage = nextLanguage;
        GameLocalization.NotifyLocaleChanged();
    }

    private void SetSelectedLanguage(string languageCode)
    {
        string nextLanguage = Normalize(languageCode);
        hasUserSelectedLanguage = true;
        ClientCloudPlayerPrefs.SetString(UserLanguagePreferenceKey, nextLanguage);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();

        if (requestedLanguage == nextLanguage) return;
        requestedLanguage = nextLanguage;
        GameLocalization.NotifyLocaleChanged();
    }

    private static string Normalize(string code) =>
        !string.IsNullOrWhiteSpace(code) && code.StartsWith("ru", StringComparison.OrdinalIgnoreCase)
            ? "ru" : "en";

    public void RestoreFromPreferences()
    {
        hasUserSelectedLanguage = ClientCloudPlayerPrefs.HasKey(UserLanguagePreferenceKey);
        requestedLanguage = hasUserSelectedLanguage
            ? Normalize(ClientCloudPlayerPrefs.GetString(UserLanguagePreferenceKey))
            : platformLanguage ?? Normalize(Application.systemLanguage.ToString());
        GameLocalization.NotifyLocaleChanged();
    }

    private void OnDestroy()
    {
        GameLocalization.Attach(null, null);
    }
}
