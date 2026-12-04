using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Code-only crafting controller backed by the shared JSON content catalog.</summary>
public sealed class Crafting : MonoBehaviour
{
    public sealed class RecipeView
    {
        public string Id { get; }
        public string Group { get; }
        public IReadOnlyList<InventoryItem> Ingredients { get; }
        public InventoryItem Result { get; }
        public string Station { get; }

        internal RecipeView(string id, string group, string station, InventoryItem[] ingredients, InventoryItem result)
        {
            Id = id;
            Group = group;
            Station = string.IsNullOrWhiteSpace(station) ? "inventory" : station;
            Ingredients = ingredients;
            Result = result;
        }
    }

    private readonly List<RecipeView> recipes = new List<RecipeView>();
    private Inventory inventory;
    private ICraftingActions actions;
    private RecipeView selected;

    public event Action<RecipeView> SelectionChanged;
    public event Action AvailabilityChanged;
    public event Action RecipesChanged;
    public IReadOnlyList<RecipeView> Recipes => recipes;
    public RecipeView Selected => selected;

    public static string GetItemName(Items item)
    {
        if (ItemRegistry.Types.TryGetValue(item, out ItemType itemType))
            return GameLocalization.ItemName(itemType.NameRu, itemType.NameEn);
        if (BlockRegistry.Types.TryGetValue(item, out BlockType blockType))
            return GameLocalization.ItemName(blockType.NameRu, blockType.NameEn);
        return item.ToString();
    }

    public void Initialize(Inventory inventoryFacade, ICraftingActions craftingActions, bool useServerCatalog = false)
    {
        if (inventory != null) return;
        inventory = inventoryFacade ?? throw new ArgumentNullException(nameof(inventoryFacade));
        actions = craftingActions ?? throw new ArgumentNullException(nameof(craftingActions));
        inventory.ContentsChanged += OnInventoryContentsChanged;
        if (useServerCatalog)
        {
            recipes.Clear();
            selected = null;
        }
        else
            LoadCatalog();
    }

    public bool CanCraft(RecipeView recipe, ushort count = 1)
    {
        if (recipe == null || inventory == null || count == 0) return false;
        var required = new List<InventoryItem>(recipe.Ingredients.Count);
        foreach (InventoryItem ingredient in recipe.Ingredients)
        {
            int scaled = ingredient.Count * count;
            if (scaled > ushort.MaxValue) return false;
            required.Add(new InventoryItem { Item = ingredient.Item, Count = scaled });
        }
        return inventory.HasBlocks(required);
    }

    public bool HasIngredient(InventoryItem ingredient) =>
        ingredient != null && inventory != null && inventory.HasSingleBlock(ingredient);

    public int CountInInventory(InventoryItem item) =>
        item == null || inventory == null ? 0 : inventory.CountBlockInInventory(item);

    public void ReplaceServerRecipes(RecipeContentDefinition[] definitions)
    {
        ContentCatalog.ValidateRecipes(definitions);
        string previousSelection = selected?.Id;
        ApplyRecipes(definitions);
        selected = recipes.Find(recipe => string.Equals(recipe.Id, previousSelection, StringComparison.Ordinal)) ??
                   (recipes.Count > 0 ? recipes[0] : null);
        RecipesChanged?.Invoke();
        SelectionChanged?.Invoke(selected);
        AvailabilityChanged?.Invoke();
    }

    public void LoadBundledRecipes()
    {
        string previousSelection = selected?.Id;
        ApplyRecipes(ContentCatalog.Document.recipes);
        selected = recipes.Find(recipe => string.Equals(recipe.Id, previousSelection, StringComparison.Ordinal)) ??
                   (recipes.Count > 0 ? recipes[0] : null);
        RecipesChanged?.Invoke();
        SelectionChanged?.Invoke(selected);
        AvailabilityChanged?.Invoke();
    }

    public bool Select(string recipeId)
    {
        RecipeView next = recipes.Find(recipe => string.Equals(recipe.Id, recipeId, StringComparison.Ordinal));
        if (next == null || ReferenceEquals(next, selected)) return next != null;
        selected = next;
        SelectionChanged?.Invoke(selected);
        return true;
    }

    public SessionActionResult CraftSelected(ushort count = 1)
    {
        if (selected == null || count == 0) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (!CanCraft(selected, count)) return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
        return actions.CraftItem(new CraftItemCommand(selected.Id, count, selected.Station));
    }

    private void LoadCatalog()
    {
        ApplyRecipes(ContentCatalog.Document.recipes);
        selected = recipes.Count > 0 ? recipes[0] : null;
    }

    private void ApplyRecipes(RecipeContentDefinition[] definitions)
    {
        recipes.Clear();
        foreach (RecipeContentDefinition definition in definitions)
        {
            var ingredients = new InventoryItem[definition.ingredients.Length];
            for (int index = 0; index < ingredients.Length; index++)
            {
                RecipeIngredientContentDefinition ingredient = definition.ingredients[index];
                ingredients[index] = new InventoryItem { Item = (Items)ingredient.itemId, Count = ingredient.count };
            }
            recipes.Add(new RecipeView(definition.key, definition.group, definition.station, ingredients,
                new InventoryItem { Item = (Items)definition.result.itemId, Count = definition.result.count }));
        }
    }

    private void OnInventoryContentsChanged() => AvailabilityChanged?.Invoke();

    private void OnDestroy()
    {
        if (inventory != null) inventory.ContentsChanged -= OnInventoryContentsChanged;
    }
}
