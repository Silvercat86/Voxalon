using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

[InitializeOnLoad]
internal sealed class MinecraftFontAssetSetup : AssetPostprocessor
{
    private const string OutputDirectory = "Assets/Game/Resources/Fonts/Minecraft";
    private const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
    // Exo 2 contains full Russian Cyrillic. Less common symbols can use Liberation Sans.
    private const string CharacterSet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789" +
        "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя" +
        " .,;:!?-–—_()[]{}<>/\\|@#$%^&*+=~'\"`€™‰†‡‹›≤≥≠≈∞√−" +
        "♥♠♣♦★☆♪♫✓✗●○■□▲▼◀▶←→↑↓↔↕";
    private static bool setupQueued;
    private static bool settingUp;

    static MinecraftFontAssetSetup()
    {
        QueueSetup();
    }

    [DidReloadScripts]
    private static void OnScriptsReloaded() => QueueSetup();

    private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
        string[] movedAssets, string[] movedFromAssetPaths)
    {
        foreach (string assetPath in importedAssets)
        {
            if (assetPath.StartsWith("Assets/Game/Fonts/"))
            {
                QueueSetup();
                return;
            }
        }
    }

    [MenuItem("Tools/Voxalon/Content/Generate UI Font Assets")]
    private static void GenerateFromMenu() => EnsureAssets();

    private static void QueueSetup()
    {
        if (setupQueued) return;
        setupQueued = true;
        EditorApplication.delayCall += EnsureAssets;
    }

    private static void EnsureAssets()
    {
        setupQueued = false;
        if (settingUp || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (AssetDatabase.LoadAssetAtPath<Font>("Assets/Game/Fonts/Exo2/Exo2-Medium.ttf") == null ||
            AssetDatabase.LoadAssetAtPath<Font>("Assets/Game/Fonts/Exo2/Exo2-SemiBold.ttf") == null ||
            AssetDatabase.LoadAssetAtPath<Font>("Assets/Game/Fonts/Exo2/Exo2-Bold.ttf") == null)
            return;

        settingUp = true;
        try
        {
            Directory.CreateDirectory(OutputDirectory);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            TMP_FontAsset fallback = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            TMP_FontAsset medium = EnsureFont("Assets/Game/Fonts/Exo2/Exo2-Medium.ttf",
                "Exo2-Medium SDF", fallback, CharacterSet);
            EnsureFont("Assets/Game/Fonts/Exo2/Exo2-SemiBold.ttf",
                "Exo2-SemiBold SDF", fallback, CharacterSet);
            EnsureFont("Assets/Game/Fonts/Exo2/Exo2-Bold.ttf",
                "Exo2-Bold SDF", fallback, CharacterSet);
            if (medium != null)
            {
                SetDefaultFont(medium, fallback);
                AssetDatabase.SaveAssets();
            }
        }
        finally
        {
            settingUp = false;
        }
    }

    private static TMP_FontAsset EnsureFont(string sourcePath, string assetName, TMP_FontAsset fallback,
        string characterSet)
    {
        string assetPath = OutputDirectory + "/" + assetName + ".asset";
        TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
        if (existing != null)
        {
            ConfigureFallback(existing, fallback);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        Font source = AssetDatabase.LoadAssetAtPath<Font>(sourcePath);
        if (source == null) return null;
        TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(source, 80, 8, GlyphRenderMode.SDFAA,
            1024, 1024, AtlasPopulationMode.Dynamic, false);
        if (fontAsset == null) return null;

        fontAsset.name = assetName;
        fontAsset.TryAddCharacters(characterSet, out string missingCharacters);
        fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;
        ConfigureFallback(fontAsset, fallback);

        AssetDatabase.CreateAsset(fontAsset, assetPath);
        if (fontAsset.atlasTextures != null)
            foreach (Texture2D atlas in fontAsset.atlasTextures)
                if (atlas != null) AssetDatabase.AddObjectToAsset(atlas, fontAsset);
        if (fontAsset.material != null) AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
        EditorUtility.SetDirty(fontAsset);
        if (!string.IsNullOrEmpty(missingCharacters))
            Debug.LogWarning("Font " + assetName + " does not contain some requested glyphs: " + missingCharacters);
        Debug.Log("Created TextMesh Pro font asset: " + assetPath);
        return fontAsset;
    }

    private static void ConfigureFallback(TMP_FontAsset font, TMP_FontAsset fallback)
    {
        if (font == null || fallback == null || fallback == font) return;
        if (font.fallbackFontAssetTable == null)
            font.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
        font.fallbackFontAssetTable.Clear();
        font.fallbackFontAssetTable.Add(fallback);
    }

    private static void SetDefaultFont(TMP_FontAsset font, TMP_FontAsset fallback)
    {
        TMP_Settings settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath);
        if (settings == null || font == null) return;
        SerializedObject serialized = new SerializedObject(settings);
        SerializedProperty defaultFont = serialized.FindProperty("m_defaultFontAsset");
        if (defaultFont != null) defaultFont.objectReferenceValue = font;
        SerializedProperty fallbacks = serialized.FindProperty("m_fallbackFontAssets");
        if (fallbacks != null && fallback != null)
        {
            bool exists = false;
            for (int i = 0; i < fallbacks.arraySize; i++)
                exists |= fallbacks.GetArrayElementAtIndex(i).objectReferenceValue == fallback;
            if (!exists)
            {
                int index = fallbacks.arraySize++;
                fallbacks.GetArrayElementAtIndex(index).objectReferenceValue = fallback;
            }
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);
    }
}
