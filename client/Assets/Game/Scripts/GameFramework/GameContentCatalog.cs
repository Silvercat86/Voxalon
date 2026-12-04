using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Serialized, product-scoped replacement for game content previously loaded from Resources.</summary>
[CreateAssetMenu(fileName = "GameContentCatalog", menuName = "Game/Content Catalog")]
public sealed class GameContentCatalog : ScriptableObject
{
    [Serializable]
    public sealed class Entry
    {
        public string key;
        public UnityEngine.Object asset;
        public int order;
    }

    [SerializeField] private Entry[] entries = Array.Empty<Entry>();
    [NonSerialized] private Dictionary<string, List<UnityEngine.Object>> index;

    public IReadOnlyList<Entry> Entries => entries ?? Array.Empty<Entry>();

    public T Load<T>(string key) where T : UnityEngine.Object
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        BuildIndexIfNeeded();
        if (!index.TryGetValue(NormalizeKey(key), out List<UnityEngine.Object> assets)) return null;
        for (int i = 0; i < assets.Count; i++)
            if (assets[i] is T typed) return typed;
        return null;
    }

    public T[] LoadAll<T>(string folder) where T : UnityEngine.Object
    {
        string prefix = NormalizeKey(folder).TrimEnd('/') + "/";
        if (prefix == "/") prefix = string.Empty;
        BuildIndexIfNeeded();
        var result = new List<T>();
        foreach (KeyValuePair<string, List<UnityEngine.Object>> pair in index)
        {
            if (prefix.Length != 0 && !pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (UnityEngine.Object asset in pair.Value)
                if (asset is T typed) result.Add(typed);
        }
        return result.ToArray();
    }

#if UNITY_EDITOR
    public void ReplaceEntries(Entry[] value)
    {
        entries = value ?? Array.Empty<Entry>();
        index = null;
    }
#endif

    private void BuildIndexIfNeeded()
    {
        if (index != null) return;
        index = new Dictionary<string, List<UnityEngine.Object>>(StringComparer.OrdinalIgnoreCase);
        if (entries == null) return;
        foreach (Entry entry in entries)
        {
            if (entry == null || entry.asset == null || string.IsNullOrWhiteSpace(entry.key)) continue;
            string key = NormalizeKey(entry.key);
            if (!index.TryGetValue(key, out List<UnityEngine.Object> assets))
                index.Add(key, assets = new List<UnityEngine.Object>(1));
            assets.Add(entry.asset);
        }
    }

    private static string NormalizeKey(string value)
    {
        string normalized = value.Trim().Replace('\\', '/').TrimStart('/');
        string extension = System.IO.Path.GetExtension(normalized);
        if (!string.IsNullOrEmpty(extension)) normalized = normalized.Substring(0, normalized.Length - extension.Length);
        return normalized;
    }
}

/// <summary>Loads product content catalogs first and falls back to genuinely shared Unity Resources.</summary>
public static class GameContent
{
    private static GameContentCatalog[] catalogs = Array.Empty<GameContentCatalog>();

    public static void Configure(GameContentCatalog sharedContent, GameContentCatalog productContent)
    {
        if (productContent != null && sharedContent != null && productContent != sharedContent)
            catalogs = new[] { productContent, sharedContent };
        else if (productContent != null) catalogs = new[] { productContent };
        else if (sharedContent != null) catalogs = new[] { sharedContent };
        else catalogs = Array.Empty<GameContentCatalog>();
    }

    public static T Load<T>(string key) where T : UnityEngine.Object
    {
        foreach (GameContentCatalog catalog in catalogs)
        {
            T asset = catalog != null ? catalog.Load<T>(key) : null;
            if (asset != null) return asset;
        }
        return Resources.Load<T>(key);
    }

    public static T[] LoadAll<T>(string folder) where T : UnityEngine.Object
    {
        var result = new List<T>();
        var seen = new HashSet<T>();
        foreach (GameContentCatalog catalog in catalogs)
        {
            if (catalog == null) continue;
            foreach (T asset in catalog.LoadAll<T>(folder))
                if (asset != null && seen.Add(asset)) result.Add(asset);
        }
        foreach (T asset in Resources.LoadAll<T>(folder))
            if (asset != null && seen.Add(asset)) result.Add(asset);
        return result.ToArray();
    }
}
