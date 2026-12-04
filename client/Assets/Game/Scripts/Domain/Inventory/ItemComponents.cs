using System;
using System.Collections.Generic;

public enum ItemTagType : byte
{
    Byte = 1,
    Int = 3,
    Long = 4,
    Float = 5,
    Double = 6,
    ByteArray = 7,
    String = 8,
    List = 9,
    Compound = 10,
    IntArray = 11
}

[Serializable]
public sealed class ItemTagValue
{
    public ItemTagType Type;
    public sbyte ByteValue;
    public int IntValue;
    public long LongValue;
    public float FloatValue;
    public double DoubleValue;
    public string StringValue;
    public byte[] ByteArrayValue;
    public int[] IntArrayValue;
    public List<ItemTagValue> ListValue;
    public Dictionary<string, ItemTagValue> CompoundValue;

    public static ItemTagValue Byte(sbyte value) => new ItemTagValue { Type = ItemTagType.Byte, ByteValue = value };
    public static ItemTagValue Int(int value) => new ItemTagValue { Type = ItemTagType.Int, IntValue = value };
    public static ItemTagValue Long(long value) => new ItemTagValue { Type = ItemTagType.Long, LongValue = value };
    public static ItemTagValue String(string value) => new ItemTagValue { Type = ItemTagType.String, StringValue = value ?? string.Empty };
    public static ItemTagValue List(ItemTagType elementType, IEnumerable<ItemTagValue> values) => new ItemTagValue
    {
        Type = ItemTagType.List,
        ByteValue = (sbyte)elementType,
        ListValue = values == null ? new List<ItemTagValue>() : new List<ItemTagValue>(values)
    };
    public static ItemTagValue Compound(Dictionary<string, ItemTagValue> values = null) => new ItemTagValue
    {
        Type = ItemTagType.Compound,
        CompoundValue = values == null ? new Dictionary<string, ItemTagValue>() :
            new Dictionary<string, ItemTagValue>(values)
    };

    public ItemTagValue DeepClone()
    {
        var clone = (ItemTagValue)MemberwiseClone();
        clone.ByteArrayValue = ByteArrayValue == null ? null : (byte[])ByteArrayValue.Clone();
        clone.IntArrayValue = IntArrayValue == null ? null : (int[])IntArrayValue.Clone();
        if (ListValue != null)
        {
            clone.ListValue = new List<ItemTagValue>(ListValue.Count);
            foreach (ItemTagValue child in ListValue) clone.ListValue.Add(child?.DeepClone());
        }
        if (CompoundValue != null)
        {
            clone.CompoundValue = new Dictionary<string, ItemTagValue>(CompoundValue.Count);
            foreach (KeyValuePair<string, ItemTagValue> pair in CompoundValue)
                clone.CompoundValue.Add(pair.Key, pair.Value?.DeepClone());
        }
        return clone;
    }
}

[Serializable]
public sealed class ItemComponents
{
    public Dictionary<string, ItemTagValue> Values = new Dictionary<string, ItemTagValue>();

    public ItemComponents DeepClone()
    {
        var clone = new ItemComponents();
        foreach (KeyValuePair<string, ItemTagValue> pair in Values)
            clone.Values.Add(pair.Key, pair.Value?.DeepClone());
        return clone;
    }

    public bool ContentEquals(ItemComponents other)
    {
        if (other == null || Values.Count != other.Values.Count) return false;
        foreach (KeyValuePair<string, ItemTagValue> pair in Values)
            if (!other.Values.TryGetValue(pair.Key, out ItemTagValue value) || !TagEquals(pair.Value, value)) return false;
        return true;
    }

    private static bool TagEquals(ItemTagValue left, ItemTagValue right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.Type != right.Type) return false;
        switch (left.Type)
        {
            case ItemTagType.Byte: return left.ByteValue == right.ByteValue;
            case ItemTagType.Int: return left.IntValue == right.IntValue;
            case ItemTagType.Long: return left.LongValue == right.LongValue;
            case ItemTagType.Float: return left.FloatValue.Equals(right.FloatValue);
            case ItemTagType.Double: return left.DoubleValue.Equals(right.DoubleValue);
            case ItemTagType.String: return left.StringValue == right.StringValue;
            case ItemTagType.ByteArray: return ArrayEquals(left.ByteArrayValue, right.ByteArrayValue);
            case ItemTagType.IntArray: return ArrayEquals(left.IntArrayValue, right.IntArrayValue);
            case ItemTagType.List:
                if (left.ByteValue != right.ByteValue || left.ListValue?.Count != right.ListValue?.Count) return false;
                if (left.ListValue == null) return true;
                for (int i = 0; i < left.ListValue.Count; i++)
                    if (!TagEquals(left.ListValue[i], right.ListValue[i])) return false;
                return true;
            case ItemTagType.Compound:
                if (left.CompoundValue?.Count != right.CompoundValue?.Count) return false;
                if (left.CompoundValue == null) return true;
                foreach (KeyValuePair<string, ItemTagValue> pair in left.CompoundValue)
                    if (!right.CompoundValue.TryGetValue(pair.Key, out ItemTagValue value) || !TagEquals(pair.Value, value)) return false;
                return true;
            default: return false;
        }
    }

    private static bool ArrayEquals<T>(T[] left, T[] right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++) if (!EqualityComparer<T>.Default.Equals(left[i], right[i])) return false;
        return true;
    }
}

public static class ItemComponentKeys
{
    public const string Damage = "game:damage";
    public const string Enchantments = "game:enchantments";
    public const string MinecraftEnchantments = "minecraft:enchantments";
    public const string CustomName = "game:custom_name";
    public const string CustomNameEn = "game:custom_name_en";
    public const string Description = "game:description";
    public const string DescriptionEn = "game:description_en";
    public const string Unbreakable = "game:unbreakable";
}

public static class ItemEnchantmentGlint
{
    public static bool HasGlint(InventoryItem item) => item != null && item.Count > 0 && HasGlint(item.Components);

    public static bool HasGlint(ItemComponents components)
    {
        if (components?.Values == null) return false;
        components.Values.TryGetValue(ItemComponentKeys.Enchantments, out ItemTagValue gameTag);
        components.Values.TryGetValue(ItemComponentKeys.MinecraftEnchantments, out ItemTagValue minecraftTag);
        return HasEntries(gameTag) || HasEntries(minecraftTag);
    }

    private static bool HasEntries(ItemTagValue tag)
    {
        if (tag == null) return false;
        if (tag.Type == ItemTagType.List) return tag.ListValue?.Count > 0;
        if (tag.Type != ItemTagType.Compound || tag.CompoundValue == null) return false;
        if (tag.CompoundValue.TryGetValue("levels", out ItemTagValue levels)) return HasEntries(levels);
        foreach (string key in tag.CompoundValue.Keys)
            if (key != "show_in_tooltip") return true;
        return false;
    }
}

public static class ItemEnchantmentDescription
{
    public static string For(ItemComponents components)
    {
        if (components?.Values == null) return string.Empty;
        int sharpness = GetLevel(components, "minecraft:sharpness", 5);
        int protection = GetLevel(components, "minecraft:protection", 4);
        int efficiency = GetLevel(components, "minecraft:efficiency", 5);
        var lines = new List<string>();
        if (sharpness > 0) lines.Add(GameLocalization.Select("Острота", "Sharpness") + " " + Roman(sharpness));
        if (protection > 0) lines.Add(GameLocalization.Select("Защита", "Protection") + " " + Roman(protection));
        if (efficiency > 0) lines.Add(GameLocalization.Select("Эффективность", "Efficiency") + " " + Roman(efficiency));
        return string.Join("\n", lines);
    }

    public static int GetLevel(ItemComponents components, string id, int maximum)
    {
        if (components?.Values == null) return 0;
        components.Values.TryGetValue(ItemComponentKeys.Enchantments, out ItemTagValue gameTag);
        int level = Level(gameTag, id, maximum);
        if (level > 0) return level;
        components.Values.TryGetValue(ItemComponentKeys.MinecraftEnchantments, out ItemTagValue minecraftTag);
        return Level(minecraftTag, id, maximum);
    }

    private static int Level(ItemTagValue tag, string id, int maximum)
    {
        if (tag?.Type == ItemTagType.List && tag.ListValue != null)
        {
            foreach (ItemTagValue entry in tag.ListValue)
            {
                if (entry?.Type != ItemTagType.Compound || entry.CompoundValue == null ||
                    !entry.CompoundValue.TryGetValue("id", out ItemTagValue name) ||
                    name?.Type != ItemTagType.String || name.StringValue != id ||
                    !entry.CompoundValue.TryGetValue("level", out ItemTagValue level)) continue;
                int valid = ValidLevel(level, maximum);
                if (valid > 0) return valid;
            }
        }
        if (tag?.Type == ItemTagType.Compound && tag.CompoundValue != null)
        {
            if (tag.CompoundValue.TryGetValue("levels", out ItemTagValue nested) &&
                nested?.Type == ItemTagType.Compound) tag = nested;
            if (tag.CompoundValue.TryGetValue(id, out ItemTagValue level)) return ValidLevel(level, maximum);
        }
        return 0;
    }

    private static int ValidLevel(ItemTagValue tag, int maximum) =>
        tag?.Type == ItemTagType.Int && tag.IntValue >= 1 && tag.IntValue <= maximum ? tag.IntValue : 0;

    private static string Roman(int level) => new[] { "", "I", "II", "III", "IV", "V" }[level];
}
