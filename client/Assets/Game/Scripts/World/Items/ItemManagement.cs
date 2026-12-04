using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using UnityEngine;






#region Items




public class ItemType
{
    public ushort Id;
    public string Name = "";
    public string NameRu = "";
    public string NameEn = "";
    public ItemCategory Category;
    public string IconPath;


    public int MaxStackSize = StackTypes.Default;

    public Texture Icon()
    {
        if (!string.IsNullOrEmpty(IconPath))
            return GameContent.Load<Texture>(IconPath);
        return ItemResourceLoader.LoadIcon(Name);
    }
    public AudioClip Sound => ItemResourceLoader.LoadSound(Name);

    public string GetName()
    {
        
        return GameLocalization.ItemName(NameRu, NameEn);
    }


    public Dictionary<string, object> Attributes = new();

    public List<string> Tags = new();
}

public static class ItemRegistry
{
    public static Dictionary<Items, ItemType> Types = new();


    public static void Register(Items itemId, ItemType itemType)
    {
        itemType.Id = checked((ushort)itemId);
        Types[itemId] = itemType;
    }
    public static void Initialize()
    {
        Types.Clear();
        foreach (ItemContentDefinition definition in ContentCatalog.Document.items)
        {
            if (!Enum.TryParse(definition.category, true, out ItemCategory category)) category = ItemCategory.Generic;
            var type = new ItemType
            {
                Name = definition.name,
                NameEn = definition.name,
                NameRu = definition.nameRu,
                Category = category,
                IconPath = $"Content/Textures/Item/{definition.icon}",
                MaxStackSize = definition.maxStack
            };
            if (Enum.TryParse(definition.tool, true, out ToolCategory tool) && tool != ToolCategory.None)
            {
                type.Attributes[AttributeKeys.ToolCategory] = tool;
                type.Attributes[AttributeKeys.MiningSpeed] = definition.miningSpeed;
                type.Attributes[AttributeKeys.MiningLevel] = definition.miningLevel;
            }
            if (definition.food > 0)
            {
                type.Attributes["Food"] = definition.food;
                type.Attributes["Saturation"] = definition.saturation;
            }
            if (definition.attackDamage > 0) type.Attributes[AttributeKeys.AttackDamage] = (float)definition.attackDamage;
            if (definition.armor > 0) type.Attributes[AttributeKeys.Armor] = definition.armor;
            if (Enum.TryParse(definition.armorSlot, true, out ArmorCategory armorSlot))
                type.Attributes[AttributeKeys.ArmorCategory] = armorSlot;
            if (!string.IsNullOrWhiteSpace(definition.armorMaterial))
                type.Attributes[AttributeKeys.ArmorMaterial] = definition.armorMaterial;
            Register((Items)definition.id, type);
        }
    }
}



static public class ItemResourceLoader
{
    public static AudioClip LoadSound(string name)
    {
        return GameContent.Load<AudioClip>($"Sounds/Items/{name}");
    }
    public static Texture LoadIcon(string name)
    {
        return GameContent.Load<Texture>($"Icons/Items/{name}");
    }

    public static Texture LoadRuneIcon(string name, int level)
    {
        return GameContent.Load<Texture>($"Icons/Runes/{name}:{level}");
    }
}

#endregion







