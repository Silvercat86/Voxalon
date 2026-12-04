using System.IO;
using UnityEditor;
using UnityEngine;

public static class GameSelectionMenu
{
    private const string AssetPath = "Assets/Game/Resources/GameProductSettings.asset";
    private const string OnlineAssetPath = "Assets/Game/GameDefinitions/VoxalonOnline.asset";
    private const string DigThroughAssetPath = "Assets/Game/GameDefinitions/DigThrough.asset";
    private const string GeometryPlaygroundAssetPath = "Assets/Game/GameDefinitions/GeometryPlayground/GeometryPlayground.asset";
    private const string TopDownPlaygroundAssetPath = "Assets/Game/GameDefinitions/TopDownPlayground/TopDownPlayground.asset";
    private const string OnlineMenu = "Tools/Voxalon/Games/VoxalonOnline";
    private const string DigThroughMenu = "Tools/Voxalon/Games/Dig Through";
    private const string GeometryPlaygroundMenu = "Tools/Voxalon/Games/Geometry Playground";
    private const string TopDownPlaygroundMenu = "Tools/Voxalon/Games/Top Down Playground";
    private const string CatalogMenu = "Tools/Voxalon/Games/Product Catalog...";

    [MenuItem(CatalogMenu, false, 70)]
    private static void OpenCatalog()
    {
        GameProductCatalogWindow window = EditorWindow.GetWindow<GameProductCatalogWindow>();
        window.titleContent = new GUIContent("Game Products");
        window.Show();
    }

    [MenuItem(OnlineMenu, false, 85)]
    private static void SelectOnline() => SelectBuiltIn(OnlineAssetPath);

    [MenuItem(OnlineMenu, true)]
    private static bool CheckOnline()
    {
        Menu.SetChecked(OnlineMenu, SelectedGame == null || SelectedGame is VoxalonOnlineGameDefinition);
        return true;
    }

    [MenuItem(DigThroughMenu, false, 86)]
    private static void SelectDigThrough() => SelectBuiltIn(DigThroughAssetPath);

    [MenuItem(DigThroughMenu, true)]
    private static bool CheckDigThrough()
    {
        Menu.SetChecked(DigThroughMenu, SelectedGame is DigThroughGameDefinition);
        return true;
    }

    [MenuItem(GeometryPlaygroundMenu, false, 87)]
    private static void SelectGeometryPlayground() => SelectBuiltIn(GeometryPlaygroundAssetPath);

    [MenuItem(GeometryPlaygroundMenu, true)]
    private static bool CheckGeometryPlayground()
    {
        Menu.SetChecked(GeometryPlaygroundMenu,
            SelectedGame == AssetDatabase.LoadAssetAtPath<GameProductDefinition>(GeometryPlaygroundAssetPath));
        return true;
    }

    [MenuItem(TopDownPlaygroundMenu, false, 88)]
    private static void SelectTopDownPlayground() => SelectBuiltIn(TopDownPlaygroundAssetPath);

    [MenuItem(TopDownPlaygroundMenu, true)]
    private static bool CheckTopDownPlayground()
    {
        Menu.SetChecked(TopDownPlaygroundMenu,
            SelectedGame == AssetDatabase.LoadAssetAtPath<GameProductDefinition>(TopDownPlaygroundAssetPath));
        return true;
    }

    private static GameProductDefinition SelectedGame =>
        AssetDatabase.LoadAssetAtPath<GameProductSettings>(AssetPath)?.Product;

    private static void SelectBuiltIn(string path)
    {
        GameProductDefinition game = AssetDatabase.LoadAssetAtPath<GameProductDefinition>(path);
        if (game == null)
        {
            Debug.LogError("Game definition asset is missing: " + path);
            return;
        }
        Select(game);
    }

    private static void Select(GameProductDefinition product)
    {
        GameProductSettings settings = LoadOrCreate();
        if (settings.Catalog != null && !settings.Catalog.Contains(product))
        {
            Debug.LogError("Game is not part of the configured product catalog: " + product.name);
            return;
        }
        settings.Product = product;
        GameProductSettings.ClearRuntimeProductSelection();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Debug.Log("Game selected: " + (product != null ? product.DisplayName : "VOXALON") +
                  ". Restart Play Mode to apply.");
    }

    internal static void SelectProduct(GameProductDefinition product) => Select(product);

    private static GameProductSettings LoadOrCreate()
    {
        GameProductSettings settings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(AssetPath);
        if (settings != null) return settings;
        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        settings = ScriptableObject.CreateInstance<GameProductSettings>();
        AssetDatabase.CreateAsset(settings, AssetPath);
        return settings;
    }
}

public sealed class GameProductCatalogWindow : EditorWindow
{
    private Vector2 scroll;

    private void OnGUI()
    {
        GameProductSettings settings = AssetDatabase.LoadAssetAtPath<GameProductSettings>(
            "Assets/Game/Resources/GameProductSettings.asset");
        GameProductCatalog catalog = settings != null ? settings.Catalog : null;
        EditorGUILayout.LabelField("Games available to the shared launch scene", EditorStyles.boldLabel);
        if (catalog == null)
        {
            EditorGUILayout.HelpBox("Assign a GameProductCatalog to GameProductSettings.", MessageType.Warning);
            return;
        }

        EditorGUILayout.ObjectField("Catalog", catalog, typeof(GameProductCatalog), false);
        if (!catalog.Validate(out System.Collections.Generic.IReadOnlyList<string> issues))
            for (int i = 0; i < issues.Count; i++)
                EditorGUILayout.HelpBox(issues[i], MessageType.Error);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        for (int i = 0; i < catalog.Products.Count; i++)
        {
            GameProductDefinition product = catalog.Products[i];
            if (product == null)
            {
                EditorGUILayout.HelpBox("Catalog entry " + i + " is empty.", MessageType.Warning);
                continue;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.ObjectField(product, typeof(GameProductDefinition), false);
                bool selected = settings.Product == product;
                if (GUILayout.Button(selected ? "Selected" : "Select", GUILayout.Width(90f)) && !selected)
                {
                    GameSelectionMenu.SelectProduct(product);
                    Repaint();
                }
            }
        }
        EditorGUILayout.EndScrollView();
        EditorGUILayout.HelpBox("Selection applies on the next Play Mode or player launch. Every product uses the same Game scene.",
            MessageType.Info);
    }
}
