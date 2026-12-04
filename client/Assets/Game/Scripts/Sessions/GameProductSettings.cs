using System.Collections.Generic;
using UnityEngine;

/// <summary>Build-wide game product choice. Saved by Tools/Voxalon/Games for Editor Play and builds.</summary>
public sealed class GameProductSettings : ScriptableObject
{
    public const string ResourceName = "GameProductSettings";
    public const string RuntimeProductPreferenceKey = "client_game_selected_product_id";
    // Keep the serialized field name for existing Resources assets while allowing
    // standalone ClientGameProductDefinition assets alongside legacy modes.
    [SerializeField] private GameProductDefinition mode;
    [SerializeField] private GameProductCatalog catalog;

    public GameProductCatalog Catalog
    {
        get => catalog;
        set => catalog = value;
    }

    public GameProductDefinition Product
    {
        get => mode;
        set => mode = value;
    }

    public GameModeDefinition Mode
    {
        get => mode as GameModeDefinition;
        set => mode = value;
    }

    public GameModeDefinition Game
    {
        get => mode as GameModeDefinition;
        set => mode = value;
    }

    public static GameProductSettings Load() => Resources.Load<GameProductSettings>(ResourceName);

    // Legacy voxel-mode resolver; a null selected product still explicitly selects VOXALON.
    public static GameModeDefinition Resolve(GameModeDefinition sceneMode)
    {
        return Resolve(Load(), sceneMode);
    }

    public static GameModeDefinition Resolve(GameProductSettings settings, GameModeDefinition sceneMode) =>
        settings != null ? settings.mode as GameModeDefinition : sceneMode;

    public static GameProductDefinition ResolveProduct(GameProductDefinition sceneProduct)
        => ResolveProduct(Load(), sceneProduct);

    public static GameProductDefinition ResolveProduct(GameProductSettings settings, GameProductDefinition sceneProduct)
        => settings != null ? settings.mode : sceneProduct;

    public static GameProductDefinition ResolveLaunchProduct(GameProductSettings settings,
        GameProductDefinition sceneProduct)
    {
        GameProductDefinition runtimeProduct = ResolveRuntimeProduct(settings);
        return runtimeProduct != null ? runtimeProduct : ResolveProduct(settings, sceneProduct);
    }

    public static GameProductDefinition ResolveRuntimeProduct(GameProductSettings settings)
    {
        if (settings == null || settings.Catalog == null || !settings.Catalog.Validate(out _)) return null;
        string runtimeProductId = PlayerPrefs.GetString(RuntimeProductPreferenceKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(runtimeProductId))
        {
            IReadOnlyList<GameProductDefinition> products = settings.Catalog.Products;
            for (int i = 0; i < products.Count; i++)
            {
                GameProductDefinition product = products[i];
                if (product != null && string.Equals(product.ProductId, runtimeProductId,
                        System.StringComparison.OrdinalIgnoreCase))
                    return product;
            }
        }
        return null;
    }

    public static bool SelectRuntimeProduct(GameProductCatalog catalog, GameProductDefinition product)
    {
        if (catalog == null || !catalog.Contains(product)) return false;
        if (!catalog.Validate(out _)) return false;
        PlayerPrefs.SetString(RuntimeProductPreferenceKey, product.ProductId);
        PlayerPrefs.Save();
        return true;
    }

    public static void ClearRuntimeProductSelection()
    {
        PlayerPrefs.DeleteKey(RuntimeProductPreferenceKey);
        PlayerPrefs.Save();
    }
}
