using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Builds one client product from the shared bootstrap scene and restores project settings.</summary>
public static class ClientGameBuildProfiles
{
    private const string SettingsPath = "Assets/Game/Resources/GameProductSettings.asset";
    private const string CatalogPath = "Assets/Game/Resources/GameProductCatalog.asset";
    private const string ProductsRoot = "Assets/Game/GameDefinitions";
    private const string ClientScriptsRoot = "Assets/Game/Scripts/ClientGames";
    private const string OwnershipManifestPath = "Assets/Editor/GameAssetOwnershipManifest.asset";

    [MenuItem("Tools/Voxalon/Games/Build Selected Product")]
    public static void BuildSelectedProduct()
    {
        GameProductSettings settings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(SettingsPath);
        GameProductCatalog catalog = AssetDatabase.LoadAssetAtPath<GameProductCatalog>(CatalogPath);
        if (settings == null || catalog == null)
            throw new InvalidOperationException("Game product settings or catalog asset is missing.");

        GameProductDefinition selected = settings.Product;
        if (selected == null || !catalog.Contains(selected))
            throw new InvalidOperationException("Select a product that belongs to the configured product catalog first.");
        if (!catalog.Validate(out IReadOnlyList<string> issues))
            throw new InvalidOperationException("Product catalog is invalid: " + string.Join("; ", issues));

        string output = EditorUtility.SaveFolderPanel("Build " + selected.DisplayName,
            Path.Combine("Build", "Games", Sanitize(selected.ProductId)), string.Empty);
        if (string.IsNullOrWhiteSpace(output)) return;
        BuildProduct(selected, settings, catalog, output);
    }

    /// <summary>CI entry point: pass -clientGameProduct &lt;id&gt; and -clientGameOutput &lt;folder&gt;.</summary>
    public static void BuildFromCommandLine()
    {
        string productId = ArgumentValue("-clientGameProduct");
        string output = ArgumentValue("-clientGameOutput");
        if (string.IsNullOrWhiteSpace(productId) || string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("Build requires -clientGameProduct <id> and -clientGameOutput <folder>.");

        GameProductSettings settings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(SettingsPath);
        GameProductCatalog catalog = AssetDatabase.LoadAssetAtPath<GameProductCatalog>(CatalogPath);
        if (settings == null || catalog == null)
            throw new InvalidOperationException("Game product settings or catalog asset is missing.");
        GameProductDefinition selected = catalog.Products.FirstOrDefault(product => product != null &&
            string.Equals(product.ProductId, productId, StringComparison.OrdinalIgnoreCase));
        if (selected == null) throw new InvalidOperationException("Unknown product ID: " + productId);
        BuildProduct(selected, settings, catalog, Path.GetFullPath(output));
    }

    public static void BuildProduct(GameProductDefinition product, GameProductSettings settings,
        GameProductCatalog catalog, string outputPath)
    {
        if (product == null || settings == null || catalog == null)
            throw new ArgumentNullException("Product, settings and catalog are required.");
        if (!catalog.Contains(product)) throw new InvalidOperationException("Product is not in the configured catalog.");
        if (!catalog.Validate(out IReadOnlyList<string> issues))
            throw new InvalidOperationException("Product catalog is invalid: " + string.Join("; ", issues));

        string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled)
            .Select(scene => scene.path).ToArray();
        if (scenes.Length == 0) throw new InvalidOperationException("No enabled bootstrap scene is configured.");
        GameAssetOwnershipManifest ownershipManifest =
            AssetDatabase.LoadAssetAtPath<GameAssetOwnershipManifest>(OwnershipManifestPath);
        if (ownershipManifest == null)
            throw new InvalidOperationException("Asset ownership manifest is missing: " + OwnershipManifestPath);
        if (!ownershipManifest.Validate(out IReadOnlyList<string> ownershipIssues))
            throw new InvalidOperationException("Asset ownership manifest is invalid: " +
                string.Join("; ", ownershipIssues));
        ProductAssetAudit assetAudit = BuildProductAssetAudit(product, scenes, ownershipManifest);
        ValidateProductAssetAudit(assetAudit, ownershipManifest);

        SerializedObject settingsObject = new SerializedObject(settings);
        SerializedObject catalogObject = new SerializedObject(catalog);
        SerializedProperty modeProperty = settingsObject.FindProperty("mode");
        SerializedProperty productsProperty = catalogObject.FindProperty("products");
        if (modeProperty == null || productsProperty == null)
            throw new InvalidOperationException("Could not find serialized product selection fields.");

        string oldModeGuid = AssetGuid(modeProperty.objectReferenceValue);
        var oldProductGuids = new List<string>(productsProperty.arraySize);
        for (int i = 0; i < productsProperty.arraySize; i++)
            oldProductGuids.Add(AssetGuid(productsProperty.GetArrayElementAtIndex(i).objectReferenceValue));

        try
        {
            modeProperty.objectReferenceValue = product;
            settingsObject.ApplyModifiedPropertiesWithoutUndo();
            productsProperty.arraySize = 1;
            productsProperty.GetArrayElementAtIndex(0).objectReferenceValue = product;
            catalogObject.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            ValidateProductDependencies(product);
            Directory.CreateDirectory(outputPath);
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(outputPath, ProductFileName(product.ProductId)),
                target = EditorUserBuildSettings.activeBuildTarget,
                extraScriptingDefines = ProductDefine(product.ProductId),
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Product build failed: " + report.summary.result);
            ValidateBuildAssemblies(report, product.ProductId);
            File.WriteAllText(Path.Combine(outputPath, "client-game-build-report.json"),
                JsonUtility.ToJson(assetAudit, true));
            Debug.Log($"Built {product.DisplayName} ({EditorUserBuildSettings.activeBuildTarget}) at {outputPath}");
        }
        finally
        {
            // BuildPlayer can unload ScriptableObject instances. Reload the assets before restoring
            // them so this cleanup still runs against live objects after successful builds.
            GameProductSettings restoredSettings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(SettingsPath);
            GameProductCatalog restoredCatalog = AssetDatabase.LoadAssetAtPath<GameProductCatalog>(CatalogPath);
            if (restoredSettings == null || restoredCatalog == null)
                throw new InvalidOperationException("Could not reload product settings after the build.");

            SerializedObject restoredSettingsObject = new SerializedObject(restoredSettings);
            restoredSettingsObject.FindProperty("mode").objectReferenceValue = AssetFromGuid(oldModeGuid);
            restoredSettingsObject.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject restoredCatalogObject = new SerializedObject(restoredCatalog);
            SerializedProperty restoreProducts = restoredCatalogObject.FindProperty("products");
            restoreProducts.arraySize = oldProductGuids.Count;
            for (int i = 0; i < oldProductGuids.Count; i++)
                restoreProducts.GetArrayElementAtIndex(i).objectReferenceValue = AssetFromGuid(oldProductGuids[i]);
            restoredCatalogObject.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(restoredSettings);
            EditorUtility.SetDirty(restoredCatalog);
            AssetDatabase.SaveAssets();
        }
    }

    private static string AssetGuid(UnityEngine.Object asset)
    {
        if (asset == null) return string.Empty;
        string path = AssetDatabase.GetAssetPath(asset);
        return string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path);
    }

    private static UnityEngine.Object AssetFromGuid(string guid)
    {
        if (string.IsNullOrEmpty(guid)) return null;
        string path = AssetDatabase.GUIDToAssetPath(guid);
        return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
    }

    private static void ValidateProductDependencies(GameProductDefinition product)
    {
        // Legacy modes (VOXALON and Dig Through) share a runtime package by design.
        // Their game-specific code is isolated by assemblies, while their prefab graph
        // belongs to the shared voxel client package.
        if (!(product is ClientGameProductDefinition)) return;
        string prefabPath = AssetDatabase.GetAssetPath(product.RuntimePackage != null
            ? product.RuntimePackage.RuntimePrefab : null);
        if (string.IsNullOrWhiteSpace(prefabPath))
            throw new InvalidOperationException(product.ProductId + " has no runtime prefab.");

        string ownFolder = ProductFolder(product.ProductId);
        string ownScriptFolder = ScriptFolder(product.ProductId);
        foreach (string dependency in AssetDatabase.GetDependencies(prefabPath, true))
        {
            if (dependency.StartsWith(ProductsRoot + "/", StringComparison.OrdinalIgnoreCase) &&
                !dependency.StartsWith(ownFolder + "/", StringComparison.OrdinalIgnoreCase) &&
                !dependency.StartsWith(ProductsRoot + "/Shared/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{product.ProductId} depends on another game's asset: {dependency}");
            if (dependency.StartsWith(ClientScriptsRoot + "/", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(ownScriptFolder) &&
                !dependency.StartsWith(ownScriptFolder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{product.ProductId} depends on another game's script: {dependency}");
        }
    }

    private static ProductAssetAudit BuildProductAssetAudit(GameProductDefinition product, string[] scenes,
        GameAssetOwnershipManifest ownershipManifest)
    {
        string productPath = AssetDatabase.GetAssetPath(product);
        string packagePath = AssetDatabase.GetAssetPath(product.RuntimePackage);
        string prefabPath = AssetDatabase.GetAssetPath(product.RuntimePackage != null
            ? product.RuntimePackage.RuntimePrefab : null);
        var roots = new List<string>(scenes);
        AddAssetPath(roots, productPath);
        AddAssetPath(roots, packagePath);
        AddAssetPath(roots, prefabPath);

        var dependenciesByRoot = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var dependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            string[] rootDependencies = AssetDatabase.GetDependencies(root, true);
            dependenciesByRoot[root] = rootDependencies;
            foreach (string dependency in rootDependencies)
                if (IsProjectAsset(dependency)) dependencies.Add(dependency.Replace('\\', '/'));
        }

        string[] resources = AssetDatabase.GetAllAssetPaths()
            .Where(path => IsProjectAsset(path) && !AssetDatabase.IsValidFolder(path) &&
                IsInsideResourcesFolder(path))
            .Select(path => path.Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var entries = new List<ProductAssetAuditEntry>(dependencies.Count);
        foreach (string dependency in dependencies.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            entries.Add(new ProductAssetAuditEntry
            {
                path = dependency,
                productOwner = ProductAssetOwner(ownershipManifest, dependency),
                includeReason = "Serialized dependency of the listed root asset(s)",
                roots = roots.Where(root => dependenciesByRoot[root]
                    .Any(path => string.Equals(path.Replace('\\', '/'), dependency,
                        StringComparison.OrdinalIgnoreCase))).ToArray()
            });

        ProductAssetAuditEntry[] resourceEntries = resources.Select(path => new ProductAssetAuditEntry
        {
            path = path,
            productOwner = ProductAssetOwner(ownershipManifest, path),
            includeReason = "Unity auto-includes every asset under a Resources folder"
        }).ToArray();
        string[] resourceWarnings = resourceEntries
            .Where(entry => !ownershipManifest.Allows(entry.productOwner, product.ProductId))
            .Select(entry => $"{entry.productOwner} Resources asset is still globally included in {product.ProductId}: {entry.path}")
            .ToArray();
        return new ProductAssetAudit
        {
            productId = product.ProductId,
            productDisplayName = product.DisplayName,
            buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
            scriptingBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(
                BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget))).ToString(),
            productDefines = ProductDefine(product.ProductId),
            ownershipManifest = OwnershipManifestPath,
            dependencyRoots = roots.ToArray(),
            dependencyClosure = entries.ToArray(),
            globalResourcesAutoIncluded = resourceEntries,
            warnings = resourceWarnings
        };
    }

    private static void ValidateProductAssetAudit(ProductAssetAudit audit,
        GameAssetOwnershipManifest ownershipManifest)
    {
        var violations = new List<string>();
        foreach (ProductAssetAuditEntry entry in audit.dependencyClosure)
        {
            string path = entry.path.Replace('\\', '/');
            string owner = ProductAssetOwner(ownershipManifest, path);
            if (!ownershipManifest.Allows(owner, audit.productId))
                violations.Add($"{owner}: {path} (root(s): " +
                    string.Join(", ", entry.roots ?? Array.Empty<string>()) + ")");
        }
        foreach (ProductAssetAuditEntry entry in audit.globalResourcesAutoIncluded ??
            Array.Empty<ProductAssetAuditEntry>())
        {
            if (!ownershipManifest.Allows(entry.productOwner, audit.productId))
                violations.Add($"globally included Resources ({entry.productOwner}): {entry.path}");
        }
        if (violations.Count > 0)
            throw new InvalidOperationException(audit.productId + " dependency graph contains forbidden or unclassified assets: " +
                string.Join("; ", violations));
    }

    private static string ProductAssetOwner(GameAssetOwnershipManifest manifest, string assetPath)
    {
        return manifest.TryResolve(assetPath, out string owner) ? owner : "unclassified";
    }

    private static bool IsInsideResourcesFolder(string path)
    {
        string normalized = path.Replace('\\', '/');
        return normalized.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsProjectAsset(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);

    private static void AddAssetPath(List<string> paths, string path)
    {
        if (IsProjectAsset(path) && !paths.Contains(path, StringComparer.OrdinalIgnoreCase))
            paths.Add(path.Replace('\\', '/'));
    }

    [Serializable]
    private sealed class ProductAssetAudit
    {
        public string productId;
        public string productDisplayName;
        public string buildTarget;
        public string scriptingBackend;
        public string[] productDefines;
        public string ownershipManifest;
        public string[] dependencyRoots;
        public ProductAssetAuditEntry[] dependencyClosure;
        public ProductAssetAuditEntry[] globalResourcesAutoIncluded;
        public string[] warnings;
    }

    [Serializable]
    private sealed class ProductAssetAuditEntry
    {
        public string path;
        public string productOwner;
        public string[] roots;
        public string includeReason;
    }

    private static void ValidateBuildAssemblies(BuildReport report, string productId)
    {
        string allowed = AssemblyName(productId);
        bool selectedAssemblyFound = false;
        foreach (BuildFile file in report.GetFiles())
        {
            string name = Path.GetFileName(file.path);
            if (!name.StartsWith("Game.", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            bool productAssembly = name.Equals(allowed, StringComparison.OrdinalIgnoreCase);
            bool otherProductAssembly = name.Equals("Game.GeometryPlayground.dll", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Game.TopDownPlayground.dll", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Game.DigThrough.dll", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Game.VoxalonOnline.dll", StringComparison.OrdinalIgnoreCase);
            if (!otherProductAssembly) continue;
            if (!productAssembly)
                throw new InvalidOperationException($"Build contains another game's product assembly '{name}' for {productId}.");

            string assemblyPath = ResolveBuildFilePath(file.path, report.summary.outputPath);
            string marker = ProductTypeMarker(name);
            bool containsProductCode = File.Exists(assemblyPath) &&
                ContainsManagedIdentifier(File.ReadAllBytes(assemblyPath), marker);
            if (!containsProductCode)
                throw new InvalidOperationException($"Build contains the selected product assembly without its code '{marker}': {name}");
            selectedAssemblyFound = true;
        }

        ScriptingImplementation backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(
            BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget)));
        if (backend == ScriptingImplementation.IL2CPP)
        {
            // IL2CPP does not ship managed DLLs or expose them through BuildReport.GetFiles.
            // Inspect UnityLinker's actual managed output before it is translated to native code.
            string strippedPath = Path.Combine("Library", "Bee", "artifacts",
                EditorUserBuildSettings.activeBuildTarget.ToString(), "ManagedStripped");
            ValidateStrippedProductAssemblies(strippedPath, allowed, productId);
            ValidateProductUiIsolation(Path.Combine(strippedPath, "Game.Runtime.dll"), productId);
            return;
        }

        string runtimeAssembly = report.GetFiles()
            .Where(file => Path.GetFileName(file.path).Equals("Game.Runtime.dll", StringComparison.OrdinalIgnoreCase))
            .Select(file => ResolveBuildFilePath(file.path, report.summary.outputPath))
            .FirstOrDefault(File.Exists);
        if (!string.IsNullOrEmpty(runtimeAssembly)) ValidateProductUiIsolation(runtimeAssembly, productId);

        if (!string.IsNullOrEmpty(allowed) && !selectedAssemblyFound)
            throw new InvalidOperationException($"Build does not contain the selected product assembly: {allowed}");
    }

    private static string ResolveBuildFilePath(string path, string buildOutputPath)
    {
        if (Path.IsPathRooted(path)) return path;
        string buildRoot = Path.GetDirectoryName(buildOutputPath);
        string candidate = Path.GetFullPath(Path.Combine(buildRoot ?? string.Empty, path));
        if (File.Exists(candidate)) return candidate;
        candidate = Path.GetFullPath(Path.Combine(buildOutputPath, path));
        return candidate;
    }

    private static void ValidateStrippedProductAssemblies(string strippedPath, string allowed, string productId)
    {
        string[] assemblies =
        {
            "Game.GeometryPlayground.dll",
            "Game.TopDownPlayground.dll",
            "Game.DigThrough.dll",
            "Game.VoxalonOnline.dll"
        };
        foreach (string assembly in assemblies)
        {
            string path = Path.Combine(strippedPath, assembly);
            if (!File.Exists(path))
            {
                if (assembly.Equals(allowed, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"IL2CPP output is missing the selected product assembly: {path}");
                continue;
            }

            if (!assembly.Equals(allowed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"IL2CPP output contains another game's product assembly: {path}");

            string marker = ProductTypeMarker(assembly);
            bool containsProductCode = ContainsManagedIdentifier(File.ReadAllBytes(path), marker);
            if (!containsProductCode)
                throw new InvalidOperationException($"IL2CPP output is missing selected product code '{marker}' for {productId}.");
        }
    }

    private static void ValidateProductUiIsolation(string runtimeAssemblyPath, string productId)
    {
        if (!File.Exists(runtimeAssemblyPath))
            throw new InvalidOperationException("Could not inspect Game.Runtime for product UI isolation: " +
                runtimeAssemblyPath);

        byte[] contents = File.ReadAllBytes(runtimeAssemblyPath);
        string[] voxalonOnlyUiMarkers =
        {
            "ServerBrowserView",
            "ServerCatalogView",
            "ServerEventUiView",
            "ServerPrimitiveView",
            "ServerUiHost",
            "ChatPlayerListView",
            "InfoSlot",
            "FirstSessionOnboardingView",
            "CraftingTradeView",
            "ContainerWindowView",
            "ContainerGridBuilder",
            "ContainerSlotView",
            "InventorySlot",
            "MinecraftItemGraphic",
            "InfoPanel",
            "OnlineAdController",
            "BuildInventoryScreen"
        };
        bool isVoxalon = productId.Equals("VoxalonOnline", StringComparison.OrdinalIgnoreCase);
        foreach (string marker in voxalonOnlyUiMarkers)
        {
            bool included = ContainsManagedIdentifier(contents, marker);
            if (!isVoxalon && included)
                throw new InvalidOperationException($"Non-Voxalon build contains Voxalon-only UI code '{marker}'.");
        }

        if (isVoxalon)
        {
            foreach (string marker in voxalonOnlyUiMarkers)
                if (!ContainsManagedIdentifier(contents, marker))
                    throw new InvalidOperationException($"Voxalon build is missing its UI code '{marker}'.");
        }
    }

    private static bool ContainsManagedIdentifier(byte[] assemblyBytes, string identifier)
    {
        string contents = System.Text.Encoding.ASCII.GetString(assemblyBytes);
        string terminated = identifier + "\0";
        int index = -1;
        while ((index = contents.IndexOf(terminated, index + 1, StringComparison.Ordinal)) >= 0)
            if (index == 0 || contents[index - 1] == '\0' || contents[index - 1] == '|') return true;
        return false;
    }

    private static string ProductTypeMarker(string assembly)
    {
        if (assembly.Equals("Game.GeometryPlayground.dll", StringComparison.OrdinalIgnoreCase))
            return "GeometryPlaygroundSwitch";
        if (assembly.Equals("Game.TopDownPlayground.dll", StringComparison.OrdinalIgnoreCase))
            return "TopDownCollectionGameModule";
        if (assembly.Equals("Game.DigThrough.dll", StringComparison.OrdinalIgnoreCase))
            return "DigThroughGameRuntime";
        return "VoxalonOnlineGameDefinition";
    }

    private static string[] ProductDefine(string id)
    {
        if (id.IndexOf("GeometryPlayground", StringComparison.OrdinalIgnoreCase) >= 0)
            return new[] { "CLIENT_GAME_GEOMETRYPLAYGROUND" };
        if (id.IndexOf("TopDown", StringComparison.OrdinalIgnoreCase) >= 0)
            return new[] { "CLIENT_GAME_TOPDOWN" };
        if (id.IndexOf("DigThrough", StringComparison.OrdinalIgnoreCase) >= 0)
            return new[] { "CLIENT_GAME_DIGTHROUGH" };
        if (id.IndexOf("VoxalonOnline", StringComparison.OrdinalIgnoreCase) >= 0)
            return new[] { "CLIENT_GAME_VOXALONONLINE" };
        return Array.Empty<string>();
    }

    private static string ProductFolder(string id)
    {
        if (id.IndexOf("Geometry", StringComparison.OrdinalIgnoreCase) >= 0)
            return ProductsRoot + "/GeometryPlayground";
        if (id.IndexOf("TopDown", StringComparison.OrdinalIgnoreCase) >= 0)
            return ProductsRoot + "/TopDownPlayground";
        return ProductsRoot + "/" + Sanitize(id);
    }

    private static string ScriptFolder(string id)
    {
        if (id.IndexOf("Geometry", StringComparison.OrdinalIgnoreCase) >= 0)
            return ClientScriptsRoot + "/GeometryPlayground/";
        if (id.IndexOf("TopDown", StringComparison.OrdinalIgnoreCase) >= 0)
            return ClientScriptsRoot + "/TopDownPlayground/";
        return null;
    }

    private static string AssemblyName(string id)
    {
        if (id.IndexOf("GeometryPlayground", StringComparison.OrdinalIgnoreCase) >= 0) return "Game.GeometryPlayground.dll";
        if (id.IndexOf("TopDown", StringComparison.OrdinalIgnoreCase) >= 0) return "Game.TopDownPlayground.dll";
        if (id.IndexOf("DigThrough", StringComparison.OrdinalIgnoreCase) >= 0) return "Game.DigThrough.dll";
        if (id.IndexOf("VoxalonOnline", StringComparison.OrdinalIgnoreCase) >= 0) return "Game.VoxalonOnline.dll";
        return string.Empty;
    }

    private static string ProductFileName(string id)
    {
        string file = Sanitize(id);
        switch (EditorUserBuildSettings.activeBuildTarget)
        {
            case BuildTarget.WebGL:
            case BuildTarget.iOS:
            case BuildTarget.StandaloneOSX:
                return file;
            case BuildTarget.Android:
                return file + ".apk";
            case BuildTarget.StandaloneWindows:
            case BuildTarget.StandaloneWindows64:
                return file + ".exe";
            default:
                return file;
        }
    }

    private static string ArgumentValue(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < arguments.Length; i++)
            if (string.Equals(arguments[i], name, StringComparison.OrdinalIgnoreCase)) return arguments[i + 1];
        return null;
    }

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Game";
        char[] chars = value.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';
        return new string(chars);
    }
}
