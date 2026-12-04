using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

[Serializable]
public sealed class ContentCatalogDocument
{
    public int format;
    public string id;
    public string version;
    public string minecraftVersion;
    public BlockContentDefinition[] blocks;
    public ItemContentDefinition[] items;
    public RecipeContentDefinition[] recipes;
    public LootTableContentDefinition[] lootTables;
}

[Serializable] public sealed class LootTableContentDefinition
{
    public string key; public int blockId; public LootPoolContentDefinition[] pools;
}
[Serializable] public sealed class LootPoolContentDefinition
{
    public int rolls; public LootEntryContentDefinition[] entries;
}
[Serializable] public sealed class LootEntryContentDefinition
{
    public int itemId; public int minCount; public int maxCount; public float chance;
}

[Serializable]
public sealed class RecipeContentDefinition
{
    public string key;
    public string group;
    public string type;
    public string station;
    public RecipeIngredientContentDefinition[] ingredients;
    public RecipeIngredientContentDefinition result;
}

[Serializable]
public sealed class RecipeIngredientContentDefinition
{
    public int itemId;
    public int count;
}

[Serializable]
public sealed class BlockContentDefinition
{
    public string key;
    public int id;
    public string name;
    public string nameRu;
    public string category;
    public string placement;
    public string interaction;
    public float breakTime;
    public float blastResistance;
    public string requiredTool;
    public string effectiveTool;
    public int requiredMiningLevel;
    public string[] textures;
    public string icon;
    public string[] upperTextures;
    public string[] tints;
    public string[] overlays;
    public string[] overlayTints;
}

[Serializable]
public sealed class ItemContentDefinition
{
    public string key;
    public int id;
    public string name;
    public string nameRu;
    public string category;
    public string tool;
    public float miningSpeed;
    public int miningLevel;
    public int maxStack;
    public int food;
    public float saturation;
    public string icon;
    public int attackDamage;
    public int armor;
    public string armorSlot;
    public string armorMaterial;
}

public static class ContentCatalog
{
    private const string ResourcePath = "Content/base-content";
    private static ContentCatalogDocument document;
    private static string hash;
    private static string baseHash;

    public static ContentCatalogDocument Document => document ??= Load();
    public static string Hash { get { _ = Document; return hash; } }
    public static string BaseHash { get { _ = Document; return baseHash; } }
    public static bool IsVoxelEncodableBlockId(int id) => id >= 0 && id <= byte.MaxValue;

    public static void ValidateRecipes(RecipeContentDefinition[] recipes)
    {
        if (recipes == null || recipes.Length > 512)
            throw new InvalidOperationException("Invalid server recipe catalog size");

        ContentCatalogDocument content = Document;
        var knownItemIds = new HashSet<int>();
        foreach (BlockContentDefinition block in content.blocks) knownItemIds.Add(block.id);
        foreach (ItemContentDefinition item in content.items) knownItemIds.Add(item.id);
        var recipeKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (RecipeContentDefinition recipe in recipes)
        {
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.key) || recipe.key.Length > 128 ||
                !recipeKeys.Add(recipe.key) || recipe.ingredients == null || recipe.ingredients.Length == 0 ||
                recipe.ingredients.Length > 9 || recipe.result == null || !knownItemIds.Contains(recipe.result.itemId) ||
                recipe.result.count <= 0 || recipe.result.count > 64)
                throw new InvalidOperationException($"Invalid server recipe: {recipe?.key ?? "<null>"}");
            if (!string.IsNullOrEmpty(recipe.type) && recipe.type != "shapeless")
                throw new InvalidOperationException($"Unsupported server recipe type: {recipe.type}");
            if (recipe.group != null && (string.IsNullOrWhiteSpace(recipe.group) ||
                !recipe.group.Contains(":") || recipe.group.Length > 128))
                throw new InvalidOperationException($"Invalid server recipe group: {recipe.key}");
            if (!string.IsNullOrEmpty(recipe.station) && recipe.station != "inventory" &&
                recipe.station != "crafting_table" && recipe.station != "furnace")
                throw new InvalidOperationException($"Unsupported server recipe station: {recipe.station}");
            foreach (RecipeIngredientContentDefinition ingredient in recipe.ingredients)
                if (ingredient == null || !knownItemIds.Contains(ingredient.itemId) || ingredient.count <= 0 || ingredient.count > 64)
                    throw new InvalidOperationException($"Invalid ingredient in server recipe: {recipe.key}");
        }
    }

    private static ContentCatalogDocument Load()
    {
        TextAsset asset = GameContent.Load<TextAsset>(ResourcePath);
        if (asset == null) throw new InvalidOperationException($"Missing content catalog: Resources/{ResourcePath}.json");
        ContentCatalogDocument value = JsonUtility.FromJson<ContentCatalogDocument>(asset.text);
        var recipes = new List<RecipeContentDefinition>(value?.recipes ?? Array.Empty<RecipeContentDefinition>());
        TextAsset[] recipeAssets = GameContent.LoadAll<TextAsset>("Content/Recipes");
        Array.Sort(recipeAssets, (left, right) => string.CompareOrdinal(left.name, right.name));
        foreach (TextAsset recipeAsset in recipeAssets)
        {
            ContentCatalogDocument recipeDocument = JsonUtility.FromJson<ContentCatalogDocument>(recipeAsset.text);
            if (recipeDocument == null || recipeDocument.format != 1 || recipeDocument.recipes == null)
                throw new InvalidOperationException($"Invalid recipe catalog: {recipeAsset.name}");
            recipes.AddRange(recipeDocument.recipes);
        }
        value.recipes = recipes.ToArray();
        var lootTables = new List<LootTableContentDefinition>(value.lootTables ?? Array.Empty<LootTableContentDefinition>());
        TextAsset[] lootAssets = GameContent.LoadAll<TextAsset>("Content/LootTables");
        Array.Sort(lootAssets, (left, right) => string.CompareOrdinal(left.name, right.name));
        foreach (TextAsset lootAsset in lootAssets)
        {
            ContentCatalogDocument lootDocument = JsonUtility.FromJson<ContentCatalogDocument>(lootAsset.text);
            if (lootDocument == null || lootDocument.format != 1 || lootDocument.lootTables == null)
                throw new InvalidOperationException($"Invalid loot table catalog: {lootAsset.name}");
            lootTables.AddRange(lootDocument.lootTables);
        }
        value.lootTables = lootTables.ToArray();
        TextAsset[] worldgenAssets = GameContent.LoadAll<TextAsset>("Content/Worldgen");
        Array.Sort(worldgenAssets, (left, right) => string.CompareOrdinal(left.name, right.name));
        TextAsset[] furnaceAssets = GameContent.LoadAll<TextAsset>("Content/Furnace");
        Array.Sort(furnaceAssets, (left, right) => string.CompareOrdinal(left.name, right.name));
        using (SHA256 sha = SHA256.Create())
        {
            var baseSource = new StringBuilder(asset.text);
            foreach (TextAsset lootAsset in lootAssets) baseSource.Append(lootAsset.text);
            foreach (TextAsset worldgenAsset in worldgenAssets) baseSource.Append(worldgenAsset.text);
            foreach (TextAsset furnaceAsset in furnaceAssets) baseSource.Append(furnaceAsset.text);
            baseHash = ComputeHash(sha, baseSource.ToString());

            var fullSource = new StringBuilder(asset.text);
            foreach (TextAsset recipeAsset in recipeAssets) fullSource.Append(recipeAsset.text);
            foreach (TextAsset lootAsset in lootAssets) fullSource.Append(lootAsset.text);
            foreach (TextAsset worldgenAsset in worldgenAssets) fullSource.Append(worldgenAsset.text);
            foreach (TextAsset furnaceAsset in furnaceAssets) fullSource.Append(furnaceAsset.text);
            hash = ComputeHash(sha, fullSource.ToString());
        }
        Validate(value);
        FurnaceCatalog.ValidateForContent(value);
        return value;
    }

    private static string ComputeHash(SHA256 sha, string source)
    {
        // Git checks out JSON with platform-specific line endings. Hash the same bytes on every platform.
        byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(source.Replace("\r\n", "\n")));
        var builder = new StringBuilder(digest.Length * 2);
        foreach (byte valueByte in digest) builder.Append(valueByte.ToString("x2"));
        return builder.ToString();
    }

    private static void Validate(ContentCatalogDocument value)
    {
        if (value == null || value.format != 1 || value.blocks == null || value.items == null || value.recipes == null || value.lootTables == null)
            throw new InvalidOperationException("Unsupported or incomplete content catalog");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var blockIds = new HashSet<int>();
        var itemIds = new HashSet<int>();
        var allNumericIds = new Dictionary<int, string>();
        foreach (BlockContentDefinition block in value.blocks)
        {
            if (block == null || string.IsNullOrWhiteSpace(block.key) || !IsVoxelEncodableBlockId(block.id) ||
                float.IsNaN(block.breakTime) || float.IsInfinity(block.breakTime) || block.breakTime < -1f ||
                !IsKnownTool(block.requiredTool, allowEmpty: true) || !IsKnownTool(block.effectiveTool, allowEmpty: true) ||
                block.requiredMiningLevel < 0 || block.requiredMiningLevel > 5 ||
                (block.requiredMiningLevel > 0 && string.IsNullOrEmpty(block.requiredTool)) ||
                block.textures == null || (block.textures.Length != 1 && block.textures.Length != 6) ||
                !keys.Add("block:" + block.key) || !blockIds.Add(block.id))
                throw new InvalidOperationException($"Invalid block definition: {block?.key ?? "<null>"}");
            allNumericIds.Add(block.id, "block " + block.key);
        }
        foreach (ItemContentDefinition item in value.items)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.key) || item.id <= 0 || item.id > ushort.MaxValue ||
                item.maxStack <= 0 || item.maxStack > 64 || !keys.Add("item:" + item.key) || !itemIds.Add(item.id))
                throw new InvalidOperationException($"Invalid item definition: {item?.key ?? "<null>"}");
            if (allNumericIds.TryGetValue(item.id, out string owner))
                throw new InvalidOperationException($"Duplicate numeric content ID {item.id}: {owner} conflicts with item {item.key}");
            allNumericIds.Add(item.id, "item " + item.key);
            bool isTool = !string.IsNullOrEmpty(item.tool);
            if (!IsKnownTool(item.tool, allowEmpty: true) ||
                (isTool && (item.miningSpeed <= 0f || float.IsNaN(item.miningSpeed) || float.IsInfinity(item.miningSpeed) ||
                    item.miningLevel <= 0 || item.miningLevel > 5)) ||
                (!isTool && (item.miningSpeed != 0f || item.miningLevel != 0)))
                throw new InvalidOperationException($"Invalid mining definition: {item.key}");
        }
        var recipeKeys = new HashSet<string>(StringComparer.Ordinal);
        bool IsKnownItem(int itemId) => blockIds.Contains(itemId) || itemIds.Contains(itemId);
        foreach (RecipeContentDefinition recipe in value.recipes)
        {
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.key) || !recipeKeys.Add(recipe.key) ||
                recipe.ingredients == null || recipe.ingredients.Length == 0 || recipe.result == null ||
                recipe.ingredients.Length > 9 || !IsKnownItem(recipe.result.itemId) ||
                recipe.result.count <= 0 || recipe.result.count > 64)
                throw new InvalidOperationException($"Invalid recipe definition: {recipe?.key ?? "<null>"}");
            if (!string.IsNullOrEmpty(recipe.type) && recipe.type != "shapeless")
                throw new InvalidOperationException($"Unsupported recipe type: {recipe.type}");
            if (recipe.group != null && (string.IsNullOrWhiteSpace(recipe.group) ||
                !recipe.group.Contains(":") || recipe.group.Length > 128))
                throw new InvalidOperationException($"Invalid recipe group: {recipe.key}");
            if (!string.IsNullOrEmpty(recipe.station) && recipe.station != "inventory" &&
                recipe.station != "crafting_table" && recipe.station != "furnace")
                throw new InvalidOperationException($"Unsupported recipe station: {recipe.station}");
            foreach (RecipeIngredientContentDefinition ingredient in recipe.ingredients)
                if (ingredient == null || !IsKnownItem(ingredient.itemId) || ingredient.count <= 0 || ingredient.count > 64)
                    throw new InvalidOperationException($"Invalid ingredient in recipe: {recipe.key}");
        }
        var lootKeys = new HashSet<string>(StringComparer.Ordinal);
        var lootBlocks = new HashSet<int>();
        foreach (LootTableContentDefinition table in value.lootTables)
        {
            if (table == null || string.IsNullOrWhiteSpace(table.key) || !blockIds.Contains(table.blockId) ||
                !lootKeys.Add(table.key) || !lootBlocks.Add(table.blockId) || table.pools == null)
                throw new InvalidOperationException($"Invalid loot table: {table?.key ?? "<null>"}");
            foreach (LootPoolContentDefinition pool in table.pools)
            {
                if (pool == null || pool.rolls <= 0 || pool.rolls > 64 || pool.entries == null || pool.entries.Length == 0)
                    throw new InvalidOperationException($"Invalid loot pool: {table.key}");
                foreach (LootEntryContentDefinition entry in pool.entries)
                    if (entry == null || !IsKnownItem(entry.itemId) || entry.minCount <= 0 || entry.maxCount < entry.minCount ||
                        entry.maxCount > 64 || entry.chance < 0f || entry.chance > 1f)
                        throw new InvalidOperationException($"Invalid loot entry: {table.key}");
            }
        }
    }

    private static bool IsKnownTool(string value, bool allowEmpty)
    {
        if (string.IsNullOrEmpty(value)) return allowEmpty;
        return Enum.TryParse(value, true, out ToolCategory tool) && tool != ToolCategory.None;
    }
}

public static class LootTableCatalog
{
    public readonly struct Stack
    {
        public readonly Items Item; public readonly int Count;
        public Stack(Items item, int count) { Item = item; Count = count; }
    }

    public static IReadOnlyList<Stack> Resolve(int blockId, System.Random random = null)
    {
        random ??= new System.Random();
        var result = new List<Stack>();
        LootTableContentDefinition table = Array.Find(ContentCatalog.Document.lootTables, value => value.blockId == blockId);
        if (table == null) return result;
        foreach (LootPoolContentDefinition pool in table.pools)
            for (int roll = 0; roll < pool.rolls; roll++)
                foreach (LootEntryContentDefinition entry in pool.entries)
                    if (random.NextDouble() <= entry.chance)
                    {
                        int count = random.Next(entry.minCount, entry.maxCount + 1);
                        int index = result.FindIndex(stack => (int)stack.Item == entry.itemId);
                        if (index < 0) result.Add(new Stack((Items)entry.itemId, count));
                        else result[index] = new Stack(result[index].Item, result[index].Count + count);
                    }
        return result;
    }
}
