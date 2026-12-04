using System.Collections;
using System.Collections.Generic;

#region Enums

public enum Items
{





    // Blocks 0-500
    Empty = 0,
    Bedrock = 1,
    Stone = 2,
    Dirt = 4,
    Grass = 3,
    Oak = 5,
    OakLeaves = 6,
    OakPlanks = 7,
    Cobblestone = 8,
    Sand = 9,
    Gravel = 10,
    Glass = 11,
    CoalOre = 12,
    IronOre = 13,
    CraftingTable = 14,
    Furnace = 15,
    Obsidian = 16,
    Chest = 17,
    GoldOre = 18,
    DiamondOre = 19,
    SpruceLog = 20,
    SprucePlanks = 21,
    SpruceLeaves = 22,
    BirchLog = 23,
    BirchPlanks = 24,
    BirchLeaves = 25,
    DarkOakLog = 26,
    DarkOakPlanks = 27,
    DarkOakLeaves = 28,
    WhiteWool = 29,
    BlackWool = 30,
    GrayWool = 31,
    RedWool = 32,
    OrangeWool = 33,
    YellowWool = 34,
    GreenWool = 35,
    CyanWool = 36,
    BlueWool = 37,
    PurpleWool = 38,
    Cactus = 39,
    ShortGrass = 40,
    Poppy = 41,
    Dandelion = 42,
    BlueOrchid = 43,
    Allium = 44,
    AzureBluet = 45,
    OxeyeDaisy = 46,
    GoldBlock = 47,
    DiamondBlock = 48,
    OakDoor = 49,
    Dynamite = 50,
    NetheriteBlock = 51,
    StoneBricks = 52,
    Sandstone = 53,
    Bricks = 54,
    MossyCobblestone = 55,
    SnowBlock = 57,









    // Items

    //Swords 501-600
    WoodenSword = 501,
    StoneSword = 502,
    IronSword = 503,
    DiamondSword = 504,
    NetheriteSword = 505,



    // Armor 601-1000
    GoldHelmet = 601,
    GoldChestplate = 602,
    GoldLeggings = 603,
    GoldBoots = 604,
    DiamondHelmet = 605,
    DiamondChestplate = 606,
    DiamondLeggings = 607,
    DiamondBoots = 608,
    IronHelmet = 609,
    IronChestplate = 610,
    IronLeggings = 611,
    IronBoots = 612,
    NetheriteHelmet = 613,
    NetheriteChestplate = 614,
    NetheriteLeggings = 615,
    NetheriteBoots = 616,




    //Bows 1001-1100

    // Pickaxes 1101-1200
    WoodenPickaxe = 1101,
    StonePickaxe = 1102,
    IronPickaxe = 1103,
    DiamondPickaxe = 1104,
    NetheritePickaxe = 1105,


    // Axes 1201-1300
    WoodenAxe = 1201,
    StoneAxe = 1202,
    IronAxe = 1203,
    DiamondAxe = 1204,
    NetheriteAxe = 1205,


    // Shovels 1301-1400
    WoodenShovel = 1301,
    StoneShovel = 1302,
    IronShovel = 1303,
    DiamondShovel = 1304,
    NetheriteShovel = 1305,
    NetheriteHoe = 1405,



    // Other Items 1701-1800
    Apple = 1701,
    Bread = 1702,
    Carrot = 1703,
    Potato = 1704,
    CookedBeef = 1705,
    CookedChicken = 1706,
    GoldenApple = 1707,
    Stick = 1801,
    Coal = 1802,
    IronIngot = 1803,
    GoldIngot = 1804,
    Diamond = 1805,
    NetheriteScrap = 1807,


    // Materials and resources



    // Potion 1901-2000


}

public enum ToolCategory : byte
{
    None,
    Pickaxe,
    Axe,
    Shovel,
    Hoe,
    Shears
}

public enum ArmorCategory : byte
{
    None,
    Helmet,
    Chestplate,
    Leggings,
    Boots
}





public enum ItemCategory : byte
{
    Generic,
    Tool,
    Armor,
    Weapon,
    Consumable,
    Magic,
    Block,
    Ranged,
    Utility,
    Rune,
    Other
}






#endregion

public static class AttributeKeys
{
    public const string Durability = "Durability";


    public const string MiningSpeed = "MiningSpeed";
    public const string MiningLevel = "MiningLevel";


    public const string Armor = "Armor";

    public const string ArmorCategory = "ArmorCategory";
    public const string ArmorMaterial = "ArmorMaterial";


    public const string AttackDamage = "AttackDamage";
    public const string AttackSpeed = "AttackSpeed";


    public const string Enchantability = "Enchantability";
    public const string MaxStackSize = "MaxStackSize";


    public const string ToolCategory = "ToolCategory";

    public const string Runes = "Runes";

    public class RuneTypes
    {
        public const string ProtectionRune = "ProtectionRune";
        public const string ThornsRune = "ThornsRune";
        public const string FireAspectRune = "FireAspectRune";
        public const string SharpnessRune = "SharpnessRune";
        public const string HealthRune = "HealthRune";
    }

    public const string AllowedItemTags = "AllowedItemTags";

    public class Tags
    {
        public class ItemTypes
        {
            public const string Tool = "Tool";
            public const string Armor = "Armor";
            public const string Block = "Block";
            public const string Fuel = "Fuel";
            public const string Weapon = "Weapon";
        }
    }
}

public class Rune
{
    public string runeName;
    public int level;
}





public static class ItemTags
{
    public const string Tool = "Tool";
    public const string Armor = "Armor";
    public const string Block = "Block";
    public const string Fuel = "Fuel";
}

public static class StackTypes
{
    public const int Single = 1;
    public const int Default = 64;
}
