using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Serialized ownership rules used by product build audits.</summary>
[CreateAssetMenu(menuName = "Voxalon/Games/Asset Ownership Manifest")]
public sealed class GameAssetOwnershipManifest : ScriptableObject
{
    [Serializable]
    public sealed class Rule
    {
        public string path;
        public bool exactPath;
        public string owner;
        public string[] allowedProducts;
    }

    [SerializeField] private Rule[] rules = Array.Empty<Rule>();

    public static Rule Prefix(string path, string owner, params string[] allowedProducts) => new Rule
    {
        path = path,
        owner = owner,
        allowedProducts = allowedProducts ?? Array.Empty<string>()
    };

    public static Rule Exact(string path, string owner, params string[] allowedProducts) => new Rule
    {
        path = path,
        exactPath = true,
        owner = owner,
        allowedProducts = allowedProducts ?? Array.Empty<string>()
    };

    public void InitializeDefaultRules()
    {
        rules = new[]
        {
            Prefix("Assets/Game/Scenes/", "shared"),
            Prefix("Assets/Game/Materials/", "shared"),
            Prefix("Assets/Game/Prefabs/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Prefix("Assets/Game/Shaders/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Prefix("Assets/Game/Textures/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Prefix("Assets/Game/GameDefinitions/Shared/", "shared"),
            Prefix("Assets/Game/GameDefinitions/GeometryPlayground/", "GeometryPlayground"),
            Prefix("Assets/Game/GameDefinitions/TopDownPlayground/", "TopDownPlayground"),
            Prefix("Assets/Game/GameDefinitions/DigThrough/", "DigThrough"),
            Prefix("Assets/Game/GameDefinitions/VoxalonOnline/", "VoxalonOnline"),
            Exact("Assets/Game/GameDefinitions/DigThrough.asset", "DigThrough"),
            Exact("Assets/Game/GameDefinitions/VoxalonOnline.asset", "VoxalonOnline"),
            Prefix("Assets/Game/GameDefinitions/", "unclassified"),
            Prefix("Assets/Game/ContentPacks/VoxelClient/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Prefix("Assets/Game/ContentPacks/VoxalonOnline/", "VoxalonOnline"),
            Prefix("Assets/Game/Scripts/ClientGames/GeometryPlayground/", "GeometryPlayground"),
            Prefix("Assets/Game/Scripts/ClientGames/TopDownPlayground/", "TopDownPlayground"),
            Prefix("Assets/Game/Scripts/ClientGames/VoxalonOnline/", "VoxalonOnline"),
            Prefix("Assets/Game/Scripts/DigThrough/", "DigThrough"),
            Prefix("Assets/Game/Scripts/ClientGames/", "unclassified"),
            Prefix("Assets/Game/Scripts/", "unclassified"),
            Prefix("Assets/Game/", "unclassified"),

            Prefix("Assets/Game/Scripts/GameFramework/", "shared"),
            Exact("Assets/Game/Scripts/ClientUi/ClientGameUiThemeDefinition.cs", "shared"),
            Prefix("Assets/Game/Scripts/Presentation/", "shared"),
            Prefix("Assets/Game/Scripts/Domain/", "shared"),
            Prefix("Assets/Game/Scripts/World/", "shared"),
            Prefix("Assets/Game/Scripts/WorldCore/", "shared"),
            Prefix("Assets/Game/Scripts/Sessions/", "shared"),
            Prefix("Assets/Game/Scripts/Networking/", "shared"),
            Prefix("Assets/Game/Scripts/Transport/", "shared"),
            Prefix("Assets/Game/Scripts/Application/", "shared"),
            Prefix("Assets/Game/Scripts/Player/", "shared"),
            Prefix("Assets/Game/Scripts/Inventory/", "shared"),
            Prefix("Assets/Game/Scripts/UI/", "shared"),
            Prefix("Assets/Game/Scripts/Platform/", "shared"),

            Exact("Assets/Game/Scripts/Inventory/InfoPanel.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/Inventory/InventorySlot.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/Inventory/MinecraftItemGraphic.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/Inventory/Crafting/CraftingTradeView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ContainerGridBuilder.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ContainerScrollGridBuilder.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ContainerSlotView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ContainerWindowView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ServerBrowserView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ServerCatalogView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ServerEventUiView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ServerPrimitiveView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ServerUiHost.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/ChatPlayerListView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/FirstSessionOnboardingView.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/UI/UiWindowCatalog.cs", "VoxalonOnline"),
            Exact("Assets/Game/Scripts/Platform/OnlineAdController.cs", "VoxalonOnline"),
            Prefix("Assets/Resources/Content/Gui/CustomGui/", "VoxalonOnline"),
            Prefix("Assets/Resources/Content/Tutorial/", "VoxalonOnline"),
            Exact("Assets/Resources/Content/ui-windows.json", "VoxalonOnline"),
            Prefix("Assets/Resources/Skins/", "VoxalonOnline"),
            Prefix("Assets/Resources/PlayerRendering/", "VoxalonOnline"),
            Exact("Assets/Resources/Materials/Minecraft Item UI.mat", "VoxalonOnline"),
            Exact("Assets/Resources/Materials/Enchantment Glint UI.mat", "VoxalonOnline"),
            Prefix("Assets/Resources/Content/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Prefix("Assets/Resources/Sounds/", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Exact("Assets/Resources/Materials/Item Voxel Unlit.mat", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Exact("Assets/Resources/Materials/Enchantment Glint 3D.mat", "VoxelClient", "DigThrough", "VoxalonOnline"),
            Exact("Assets/Game/Resources/GameProductCatalog.asset", "shared"),
            Exact("Assets/Game/Resources/GameProductSettings.asset", "shared"),
            Prefix("Assets/Game/Resources/Fonts/Minecraft/", "shared"),
            Prefix("Assets/PluginYourGames/", "shared"),
            Prefix("Assets/Settings/", "shared"),
            Prefix("Assets/TextMesh Pro/", "shared"),
            Prefix("Assets/TextMesh Pro/Resources/", "shared"),

            Exact("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Drop Shadow.mat", "shared"),
            Exact("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset", "shared"),
            Exact("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Outline.mat", "shared"),
            Exact("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset", "shared"),
            Exact("Assets/TextMesh Pro/Resources/LineBreaking Following Characters.txt", "shared"),
            Exact("Assets/TextMesh Pro/Resources/LineBreaking Leading Characters.txt", "shared"),
            Exact("Assets/TextMesh Pro/Resources/Sprite Assets/EmojiOne.asset", "shared"),
            Exact("Assets/TextMesh Pro/Resources/Style Sheets/Default Style Sheet.asset", "shared"),
            Exact("Assets/TextMesh Pro/Resources/TMP Settings.asset", "shared")
        };
    }

    [MenuItem("Tools/Voxalon/Games/Create Asset Ownership Manifest")]
    public static void CreateDefaultAsset()
    {
        const string path = "Assets/Editor/GameAssetOwnershipManifest.asset";
        GameAssetOwnershipManifest manifest = AssetDatabase.LoadAssetAtPath<GameAssetOwnershipManifest>(path);
        if (manifest == null)
        {
            manifest = CreateInstance<GameAssetOwnershipManifest>();
            manifest.InitializeDefaultRules();
            AssetDatabase.CreateAsset(manifest, path);
        }
        else
        {
            Debug.Log("Asset ownership manifest already exists; existing rules were preserved.");
            return;
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    public static void RebuildDefaultAsset()
    {
        const string path = "Assets/Editor/GameAssetOwnershipManifest.asset";
        GameAssetOwnershipManifest manifest = AssetDatabase.LoadAssetAtPath<GameAssetOwnershipManifest>(path);
        if (manifest == null)
        {
            manifest = CreateInstance<GameAssetOwnershipManifest>();
            AssetDatabase.CreateAsset(manifest, path);
        }
        manifest.InitializeDefaultRules();
        EditorUtility.SetDirty(manifest);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    public IReadOnlyList<Rule> Rules => rules ?? Array.Empty<Rule>();

    public bool TryResolve(string assetPath, out string owner)
    {
        string normalized = Normalize(assetPath);
        Rule match = Rules
            .Where(rule => rule != null && !string.IsNullOrWhiteSpace(rule.path))
            .Where(rule => rule.exactPath
                ? normalized.Equals(Normalize(rule.path), StringComparison.OrdinalIgnoreCase)
                : normalized.StartsWith(Normalize(rule.path), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(rule => Normalize(rule.path).Length)
            .FirstOrDefault();
        if (match == null)
        {
            owner = normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                ? "unclassified" : "shared";
            return owner != "unclassified";
        }

        owner = match.owner;
        return !string.IsNullOrWhiteSpace(owner);
    }

    public bool Allows(string owner, string productId)
    {
        if (string.Equals(owner, "shared", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(owner, "unclassified", StringComparison.OrdinalIgnoreCase)) return false;
        Rule[] ownerRules = Rules.Where(rule => rule != null &&
            string.Equals(rule.owner, owner, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (ownerRules.Length == 0) return owner.Equals(productId, StringComparison.OrdinalIgnoreCase);
        return ownerRules.Any(rule => string.Equals(owner, productId, StringComparison.OrdinalIgnoreCase) ||
            (rule.allowedProducts ?? Array.Empty<string>()).Any(allowed =>
                string.Equals(allowed, productId, StringComparison.OrdinalIgnoreCase)));
    }

    public bool Validate(out IReadOnlyList<string> issues)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Rule rule in Rules)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.path) || string.IsNullOrWhiteSpace(rule.owner))
            {
                found.Add("Every ownership rule needs a path and owner.");
                continue;
            }
            string key = (rule.exactPath ? "=" : "*") + Normalize(rule.path);
            if (!seen.Add(key)) found.Add("Duplicate ownership rule: " + rule.path);
            if (!key.StartsWith("*Assets/", StringComparison.OrdinalIgnoreCase) &&
                !key.StartsWith("=Assets/", StringComparison.OrdinalIgnoreCase))
                found.Add("Ownership paths must be project-relative Assets paths: " + rule.path);
        }
        issues = found;
        return found.Count == 0;
    }

    private static string Normalize(string path) => (path ?? string.Empty).Replace('\\', '/').Trim();
}
