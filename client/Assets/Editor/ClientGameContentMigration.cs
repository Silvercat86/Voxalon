using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Moves non-shared Resources into explicit product content catalogs and preserves their Unity GUIDs.</summary>
public static class ClientGameContentMigration
{
    private const string OldResourcesRoot = "Assets/Resources/";
    private const string ContentRoot = "Assets/Game/ContentPacks";
    private const string VoxelRoot = ContentRoot + "/VoxelClient";
    private const string VoxalonRoot = ContentRoot + "/VoxalonOnline";
    private const string VoxelCatalogPath = VoxelRoot + "/VoxelContentCatalog.asset";
    private const string VoxalonCatalogPath = VoxalonRoot + "/VoxalonUiContentCatalog.asset";
    private const string SharedPackagePath = "Assets/Game/GameDefinitions/Shared/VoxelRuntimePackage.asset";
    private const string VoxalonProductPath = "Assets/Game/GameDefinitions/VoxalonOnline.asset";

    [MenuItem("Tools/Voxalon/Games/Migrate and Bake Product Content")]
    public static void MigrateAndBakeContentCatalogs()
    {
        string[] sourceAssets = AssetDatabase.GetAllAssetPaths()
            .Where(path => path.StartsWith(OldResourcesRoot, StringComparison.OrdinalIgnoreCase) &&
                !AssetDatabase.IsValidFolder(path) && !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var plannedMoves = new List<(string Source, string Target)>();
        foreach (string source in sourceAssets)
        {
            string owner = ResourceOwner(source);
            if (owner == null) continue;
            string root = owner == "VoxalonOnline" ? VoxalonRoot : VoxelRoot;
            string relative = source.Substring(OldResourcesRoot.Length);
            plannedMoves.Add((source, root + "/" + relative));
        }

        foreach ((string source, string target) in plannedMoves)
        {
            string targetDirectory = Path.GetDirectoryName(target)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(targetDirectory)) Directory.CreateDirectory(targetDirectory);
            if (AssetDatabase.LoadMainAssetAtPath(target) != null)
                throw new InvalidOperationException("Content migration target already exists: " + target);
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        AssetDatabase.StartAssetEditing();
        try
        {
            foreach ((string source, string target) in plannedMoves)
            {
                string error = AssetDatabase.MoveAsset(source, target);
                if (!string.IsNullOrEmpty(error))
                    throw new InvalidOperationException($"Could not move {source} to {target}: {error}");
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        GameContentCatalog voxelCatalog = BakeCatalog(VoxelRoot, VoxelCatalogPath);
        GameContentCatalog voxalonCatalog = BakeCatalog(VoxalonRoot, VoxalonCatalogPath);
        AssignCatalog(SharedPackagePath, "contentCatalog", voxelCatalog);
        AssignCatalog(VoxalonProductPath, "productContent", voxalonCatalog);
        AssetDatabase.SaveAssets();
        Debug.Log($"Product content migration complete: {plannedMoves.Count} assets moved, " +
            $"{voxelCatalog.Entries.Count} shared voxel entries, {voxalonCatalog.Entries.Count} VOXALON UI entries.");
    }

    private static string ResourceOwner(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (normalized.Equals("Assets/Resources/Content/Gui/CustomGui/voxalon_logo.png", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Assets/Resources/Content/Gui/CustomGui/Hud/Primitives/meteor_arrow.png", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Assets/Resources/Content/Tutorial/", StringComparison.OrdinalIgnoreCase))
            return "VoxalonOnline";
        if (normalized.StartsWith("Assets/Resources/Content/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Assets/Resources/Skins/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Assets/Resources/PlayerRendering/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Assets/Resources/Materials/Minecraft Item UI.mat", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Assets/Resources/Materials/Enchantment Glint UI.mat", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Assets/Resources/Sounds/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Assets/Resources/Materials/Item Voxel Unlit.mat", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Assets/Resources/Materials/Enchantment Glint 3D.mat", StringComparison.OrdinalIgnoreCase))
            return "VoxelClient";
        return null;
    }

    private static GameContentCatalog BakeCatalog(string root, string assetPath)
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
