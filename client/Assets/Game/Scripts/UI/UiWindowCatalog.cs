using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class UiWindowCatalogDocument
{
    public int format;
    public UiWindowDefinition[] windows;
}

[Serializable]
public sealed class UiWindowDefinition
{
    public string key;
    public string title;
    public string titleEn;
    public string LocalizedTitle => GameLocalization.Select(title, titleEn);
    public float width;
    public float height;
    public Vector2 Size => new Vector2(width, height);
}

/// <summary>Single data source for every named runtime window.</summary>
public static class UiWindowCatalog
{
    private static Dictionary<string, UiWindowDefinition> definitions;

    public static UiWindowDefinition Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Window key is required", nameof(key));
        EnsureLoaded();
        if (!definitions.TryGetValue(key, out UiWindowDefinition definition))
            throw new InvalidOperationException("Unknown UI window: " + key);
        return definition;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => definitions = null;

    private static void EnsureLoaded()
    {
        if (definitions != null) return;
        TextAsset asset = GameContent.Load<TextAsset>("Content/ui-windows");
        UiWindowCatalogDocument document = asset == null ? null : JsonUtility.FromJson<UiWindowCatalogDocument>(asset.text);
        if (document == null || document.format != 1 || document.windows == null)
            throw new InvalidOperationException("Missing or invalid Resources/Content/ui-windows.json");
        definitions = new Dictionary<string, UiWindowDefinition>(StringComparer.Ordinal);
        foreach (UiWindowDefinition definition in document.windows)
        {
            if (definition == null || string.IsNullOrWhiteSpace(definition.key) || definition.width <= 0 ||
                definition.height <= 0 || definitions.ContainsKey(definition.key))
                throw new InvalidOperationException("Invalid UI window definition");
            definitions.Add(definition.key, definition);
        }
    }
}
