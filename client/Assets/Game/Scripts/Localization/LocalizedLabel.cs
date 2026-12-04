using UnityEngine;
using TMPro;

/// <summary>Updates runtime-created TMP text when the platform-selected locale changes.</summary>
[RequireComponent(typeof(TMP_Text))]
public sealed class LocalizedLabel : MonoBehaviour
{
    private TMP_Text target;
    private string russian;
    private string english;

    public static void Bind(TMP_Text label, string key, string english = null)
    {
        if (label == null) return;
        MinecraftTypography.ApplyBody(label);
        label.text = GameLocalization.Select(key, english ?? GameLocalization.EnglishFor(key));
        LocalizedLabel binding = label.GetComponent<LocalizedLabel>();
        if (binding == null) binding = label.gameObject.AddComponent<LocalizedLabel>();
        binding.Bind(key, english);
    }

    public void Bind(string key, string englishFallback = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new System.ArgumentException("A localization table key is required.", nameof(key));

        target = GetComponent<TMP_Text>();
        russian = key;
        english = string.IsNullOrWhiteSpace(englishFallback)
            ? GameLocalization.EnglishFor(key)
            : englishFallback;
        GameLocalization.Changed -= OnLocaleChanged;
        GameLocalization.Changed += OnLocaleChanged;
        ApplyCurrentLanguage();
    }

    private void OnLocaleChanged() => ApplyCurrentLanguage();

    private void ApplyCurrentLanguage()
    {
        if (target != null) target.text = GameLocalization.Select(russian, english);
    }

    private void OnDestroy() => GameLocalization.Changed -= OnLocaleChanged;
}
