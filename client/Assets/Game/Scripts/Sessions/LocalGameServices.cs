using System;
using UnityEngine;

public readonly struct LocalBlockDestroyed
{
    public readonly BlockPosition Position;
    public readonly ushort OriginalVoxel;
    public readonly Items HeldItem;
    public readonly bool Creative;

    public LocalBlockDestroyed(BlockPosition position, ushort originalVoxel, Items heldItem, bool creative)
    {
        Position = position;
        OriginalVoxel = originalVoxel;
        HeldItem = heldItem;
        Creative = creative;
    }
}

public interface ILocalMiningService
{
    MiningRuleResult Resolve(BlockType block, Items heldItem, ItemComponents components);
}

/// <summary>Return false to retain Voxalon generation at this position. Coordinates are world cells.</summary>
public interface ILocalVoxelGenerator
{
    bool TryGenerate(BlockPosition position, int seed, out byte blockId);
}

/// <summary>Executes local destruction, including the chosen loot policy. Never used online.</summary>
public interface ILocalBlockBreakService
{
    void Break(World world, Vector3Int position, Items block, BlockType definition, Items heldItem, bool creative);
}

/// <summary>Storage for session-owned containers/life/starter state, not a whole-world save.</summary>
public interface ILocalSessionStore
{
    bool HasKey(string key);
    int GetInt(string key, int fallback = 0);
    string GetString(string key);
    void SetInt(string key, int value);
    void SetString(string key, string value);
    void DeleteKey(string key);
    void Save();
}

/// <summary>Preserves Voxalon save keys while isolating other games on the same client.</summary>
public static class LocalGameSaveKeys
{
    private static string prefix = string.Empty;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => prefix = string.Empty;

    public static void SelectGame(GameModeDefinition game)
    {
        string name = game?.LocalSaveNamespace;
        prefix = string.IsNullOrWhiteSpace(name) ? string.Empty : name + ".";
    }

    public static string For(string key) => prefix + key;
}

public sealed class VoxalonLocalMiningService : ILocalMiningService
{
    public MiningRuleResult Resolve(BlockType block, Items heldItem, ItemComponents components)
    {
        ToolCategory tool = ToolCategory.None;
        float speed = 1f;
        int level = 0;
        if (ItemRegistry.Types.TryGetValue(heldItem, out ItemType item))
        {
            if (item.Attributes.TryGetValue(AttributeKeys.ToolCategory, out object value)) tool = (ToolCategory)value;
            if (item.Attributes.TryGetValue(AttributeKeys.MiningSpeed, out value)) speed = Convert.ToSingle(value);
            if (item.Attributes.TryGetValue(AttributeKeys.MiningLevel, out value)) level = Convert.ToInt32(value);
        }
        return MiningRules.Resolve(new MiningBlockDefinition(block.BreakTime, block.RequiredTool,
            block.EffecientTool, block.RequiredMiningLevel), new MiningItemDefinition(tool, speed, level,
            ItemEnchantmentDescription.GetLevel(components, "minecraft:efficiency", 5)));
    }
}

public sealed class VoxalonLocalBlockBreakService : ILocalBlockBreakService
{
    public void Break(World world, Vector3Int position, Items block, BlockType definition, Items heldItem, bool creative)
    {
        if (creative) world.GetChunkFromVector3(position).EditVoxelWithState(position, Items.Empty, 0);
        else definition.breakBlock(position, block, heldItem);
    }
}

public sealed class VoxalonLocalSessionStore : ILocalSessionStore
{
    public bool HasKey(string key) => ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key));
    public int GetInt(string key, int fallback = 0) => ClientCloudPlayerPrefs.GetInt(LocalGameSaveKeys.For(key), fallback);
    public string GetString(string key) => ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(key));
    public void SetInt(string key, int value) => ClientCloudPlayerPrefs.SetInt(LocalGameSaveKeys.For(key), value);
    public void SetString(string key, string value) => ClientCloudPlayerPrefs.SetString(LocalGameSaveKeys.For(key), value);
    public void DeleteKey(string key) => ClientCloudPlayerPrefs.DeleteKey(LocalGameSaveKeys.For(key));
    public void Save() => ClientCloudPlayerPrefs.Save();
}

/// <summary>Fresh defaults per run. Replacing one service preserves all other defaults.</summary>
public sealed class LocalGameServicesBuilder
{
    public ILocalMiningService Mining { get; set; } = new VoxalonLocalMiningService();
    public ILocalBlockBreakService BlockBreaking { get; set; } = new VoxalonLocalBlockBreakService();
    public ILocalSessionStore SessionStore { get; set; } = new VoxalonLocalSessionStore();

    public LocalGameServices Build() => new LocalGameServices(Mining, BlockBreaking, SessionStore);
}

public sealed class LocalGameServices
{
    public ILocalMiningService Mining { get; }
    public ILocalBlockBreakService BlockBreaking { get; }
    public ILocalSessionStore SessionStore { get; }

    public LocalGameServices(ILocalMiningService mining, ILocalBlockBreakService blockBreaking, ILocalSessionStore sessionStore)
    {
        Mining = mining ?? throw new ArgumentNullException(nameof(mining));
        BlockBreaking = blockBreaking ?? throw new ArgumentNullException(nameof(blockBreaking));
        SessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
    }
}
