using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Authoritative list of launchable game products available to the client.</summary>
[CreateAssetMenu(fileName = "GameProductCatalog", menuName = "Voxalon/Games/Product Catalog")]
public sealed class GameProductCatalog : ScriptableObject
{
    [SerializeField] private List<GameProductDefinition> products = new List<GameProductDefinition>();

    public IReadOnlyList<GameProductDefinition> Products => products == null
        ? Array.Empty<GameProductDefinition>()
        : (IReadOnlyList<GameProductDefinition>)products;

    public bool Contains(GameProductDefinition product)
    {
        if (product == null || products == null) return false;
        for (int i = 0; i < products.Count; i++)
            if (products[i] == product) return true;
        return false;
    }

    public bool Validate(out IReadOnlyList<string> issues)
    {
        var foundIssues = new List<string>();
        var productIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (products == null)
        {
            foundIssues.Add("The product list is missing.");
            issues = foundIssues;
            return false;
        }

        for (int i = 0; i < products.Count; i++)
        {
            GameProductDefinition product = products[i];
            if (product == null)
            {
                foundIssues.Add("Entry " + i + " is empty.");
                continue;
            }

            if (!productIds.Add(product.ProductId))
                foundIssues.Add("Duplicate product ID: " + product.ProductId);
            if (product.RuntimePackage == null)
                foundIssues.Add(product.ProductId + " has no runtime package.");
            else if (product is ClientGameProductDefinition)
            {
                if (product.RuntimePackage.ClientRuntime == null ||
                    product.RuntimePackage.ClientRuntime.RuntimePrefab == null)
                    foundIssues.Add(product.ProductId + " has no client runtime definition or prefab.");
            }
            else if (product.RuntimePackage.RuntimePrefab == null)
                foundIssues.Add(product.ProductId + " has no runtime prefab.");
        }

        issues = foundIssues;
        return foundIssues.Count == 0;
    }
}
