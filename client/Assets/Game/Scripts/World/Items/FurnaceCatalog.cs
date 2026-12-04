using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable] public sealed class FurnaceRecipeContentDefinition
{
    public string key;
    public int inputItemId;
    public int resultItemId;
    public int resultCount;
    public int cookTimeMs;
}

[Serializable] public sealed class FurnaceFuelContentDefinition
{
    public int itemId;
    public int burnTimeMs;
}

#pragma warning disable CS0649 // JsonUtility populates these DTO fields through reflection.
[Serializable] internal sealed class FurnaceRecipeDocument { public int format; public FurnaceRecipeContentDefinition[] recipes; }
[Serializable] internal sealed class FurnaceFuelDocument { public int format; public FurnaceFuelContentDefinition[] fuels; }
#pragma warning restore CS0649

/// <summary>Shared, data-driven smelting and fuel definitions used by offline play and the server content hash.</summary>
public static class FurnaceCatalog
{
    private static FurnaceRecipeContentDefinition[] recipes;
    private static FurnaceFuelContentDefinition[] fuels;
    private static Dictionary<int, FurnaceRecipeContentDefinition> recipesByInput;
    private static Dictionary<int, FurnaceFuelContentDefinition> fuelsByItem;

    public static IReadOnlyList<FurnaceRecipeContentDefinition> Recipes { get { EnsureLoaded(); return recipes; } }
    public static IReadOnlyList<FurnaceFuelContentDefinition> Fuels { get { EnsureLoaded(); return fuels; } }

    public static bool TryGetRecipe(Items input, out FurnaceRecipeContentDefinition recipe)
    {
        EnsureLoaded(); return recipesByInput.TryGetValue((int)input, out recipe);
    }

    public static bool TryGetFuel(Items item, out FurnaceFuelContentDefinition fuel)
    {
        EnsureLoaded(); return fuelsByItem.TryGetValue((int)item, out fuel);
    }

    internal static void ValidateForContent(ContentCatalogDocument content)
    {
        EnsureLoaded();
        var known = new HashSet<int>();
        foreach (BlockContentDefinition block in content.blocks) known.Add(block.id);
        foreach (ItemContentDefinition item in content.items) known.Add(item.id);
        foreach (FurnaceRecipeContentDefinition recipe in recipes)
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.key) || !known.Contains(recipe.inputItemId) ||
                !known.Contains(recipe.resultItemId) || recipe.resultCount <= 0 || recipe.resultCount > 64 ||
                recipe.cookTimeMs <= 0 || recipe.cookTimeMs > 4 * 60 * 60 * 1000)
                throw new InvalidOperationException("Invalid furnace recipe: " + (recipe?.key ?? "<null>"));
        foreach (FurnaceFuelContentDefinition fuel in fuels)
            if (fuel == null || !known.Contains(fuel.itemId) || fuel.burnTimeMs <= 0 || fuel.burnTimeMs > 4 * 60 * 60 * 1000)
                throw new InvalidOperationException("Invalid furnace fuel");
    }

    private static void EnsureLoaded()
    {
        if (recipes != null) return;
        TextAsset[] assets = GameContent.LoadAll<TextAsset>("Content/Furnace");
        Array.Sort(assets, (left, right) => string.CompareOrdinal(left.name, right.name));
        foreach (TextAsset asset in assets)
        {
            FurnaceRecipeDocument recipeDocument = JsonUtility.FromJson<FurnaceRecipeDocument>(asset.text);
            FurnaceFuelDocument fuelDocument = JsonUtility.FromJson<FurnaceFuelDocument>(asset.text);
            if (recipeDocument != null && recipeDocument.format == 1 && recipeDocument.recipes != null)
            {
                if (recipes != null) throw new InvalidOperationException("Duplicate furnace recipe catalog");
                recipes = recipeDocument.recipes;
            }
            else if (fuelDocument != null && fuelDocument.format == 1 && fuelDocument.fuels != null)
            {
                if (fuels != null) throw new InvalidOperationException("Duplicate furnace fuel catalog");
                fuels = fuelDocument.fuels;
            }
        }
        if (recipes == null || fuels == null) throw new InvalidOperationException("Missing furnace content catalog");
        recipesByInput = new Dictionary<int, FurnaceRecipeContentDefinition>();
        foreach (FurnaceRecipeContentDefinition recipe in recipes)
        {
            if (recipe == null || recipesByInput.ContainsKey(recipe.inputItemId))
                throw new InvalidOperationException("Duplicate furnace recipe input");
            recipesByInput.Add(recipe.inputItemId, recipe);
        }
        fuelsByItem = new Dictionary<int, FurnaceFuelContentDefinition>();
        foreach (FurnaceFuelContentDefinition fuel in fuels)
        {
            if (fuel == null || fuelsByItem.ContainsKey(fuel.itemId))
                throw new InvalidOperationException("Duplicate furnace fuel");
            fuelsByItem.Add(fuel.itemId, fuel);
        }
    }
}
