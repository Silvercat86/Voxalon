#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Rebuilds product content catalogs from their asset folders after content imports.</summary>
public static class GameContentCatalogBaker
{
    private const string VoxelRoot = "Assets/Game/ContentPacks/VoxelClient";
    private const string VoxalonRoot = "Assets/Game/ContentPacks/VoxalonOnline";
    private const string VoxelCatalogPath = VoxelRoot + "/VoxelContentCatalog.asset";
    private const string VoxalonCatalogPath = VoxalonRoot + "/VoxalonUiContentCatalog.asset";
    private const string SharedPackagePath = "Assets/Game/GameDefinitions/Shared/VoxelRuntimePackage.asset";
    private const string VoxalonProductPath = "Assets/Game/GameDefinitions/VoxalonOnline.asset";

    [MenuItem("Tools/Voxalon/Games/Rebuild Product Content Catalogs")]
    public static void BakeAll()
    {
        GameContentCatalog voxel = BakeCatalog(VoxelRoot, VoxelCatalogPath);
        GameContentCatalog voxalon = BakeCatalog(VoxalonRoot, VoxalonCatalogPath);
        AssignCatalog(SharedPackagePath, "contentCatalog", voxel);
        AssignCatalog(VoxalonProductPath, "productContent", voxalon);
        AssetDatabase.SaveAssets();
        Debug.Log($"Product content catalogs rebuilt: {voxel.Entries.Count} shared voxel entries, " +
            $"{voxalon.Entries.Count} VOXALON UI entries.");
    }

    public static GameContentCatalog BakeCatalog(string root, string assetPath)
    {
        GameContentCatalog catalog = AssetDatabase.LoadAssetAtPath<GameContentCatalog>(assetPath);
        if (catalog == null)
        {
            string directory = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            catalog = ScriptableObject.CreateInstance<GameContentCatalog>();
            AssetDatabase.CreateAsset(catalog, assetPath);
        }

        string prefix = root.TrimEnd('/') + "/";
        var entries = new List<GameContentCatalog.Entry>();
        foreach (string path in AssetDatabase.GetAllAssetPaths()
            .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                !AssetDatabase.IsValidFolder(path) &&
                !string.Equals(path, assetPath, StringComparison.OrdinalIgnoreCase)))
        {
            string key = path.Substring(prefix.Length);
            string extension = Path.GetExtension(key);
            if (!string.IsNullOrEmpty(extension)) key = key.Substring(0, key.Length - extension.Length);
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
            for (int i = 0; i < assets.Length; i++)
                if (assets[i] != null)
                    entries.Add(new GameContentCatalog.Entry { key = key, asset = assets[i], order = i });
        }

        entries.Sort((left, right) =>
        {
            int keyOrder = string.Compare(left.key, right.key, StringComparison.OrdinalIgnoreCase);
            return keyOrder != 0 ? keyOrder : left.order.CompareTo(right.order);
        });
        catalog.ReplaceEntries(entries.ToArray());
        EditorUtility.SetDirty(catalog);
        return catalog;
    }

    private static void AssignCatalog(string assetPath, string propertyName, GameContentCatalog catalog)
    {
        UnityEngine.Object target = AssetDatabase.LoadMainAssetAtPath(assetPath);
        if (target == null) throw new InvalidOperationException("Required content owner asset is missing: " + assetPath);
        var serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(propertyName);
        if (property == null) throw new InvalidOperationException($"Missing serialized field '{propertyName}' in {assetPath}");
        property.objectReferenceValue = catalog;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
    }
}
#endif
