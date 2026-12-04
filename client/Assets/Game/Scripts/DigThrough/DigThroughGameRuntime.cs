#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

[Serializable]
public sealed class DigThroughProgress
{
    public int version = 1;
    public int wall;
    public int coins;
    public int damageLevel;
    public int speedLevel;
    public int abilityLevel;
    public int destroyed;
    public bool completed;
}

public sealed class DigThroughGameRuntime : GameModeRuntime
{
    private const string SaveKey = "ProgressV1";
    private readonly ILocalSessionStore store = new VoxalonLocalSessionStore();
    private readonly DigThroughWallGenerator generator = new DigThroughWallGenerator();
    private DigThroughBrokenBlocks brokenBlocks;
    private DigThroughBlockDamageService damage;
    private DigThroughMiningInput miningInput;
    private DigThroughHud hud;
    private World world;
    private Player player;
    private PlayerMotor motor;
    private Inventory inventory;
    private DigThroughProgress progress;
    private DigThroughCorridorRepair corridorRepair;
    private float nextSaveAt;
    private bool dirty;

    public DigThroughProgress Progress => progress;
    public DigThroughWall CurrentWall => DigThroughWalls.Levels[progress.wall];
    public bool InShopGap => !progress.completed && player != null &&
        DigThroughWalls.IsShopGap(progress.wall, player.Position.z);
    public float Depth => Mathf.Clamp01((player.Position.z - CurrentWall.WallStartZ) /
        (CurrentWall.ExitZ - CurrentWall.WallStartZ));
    public int Damage => 1 + progress.damageLevel;
    public float HitInterval => Mathf.Max(.12f, .48f - progress.speedLevel * .045f);
    public int DamageCost => 8 * (progress.damageLevel + 1) * (progress.damageLevel + 1);
    public int SpeedCost => 10 * (progress.speedLevel + 1) * (progress.speedLevel + 1);
    public int AbilityCost => 25 * (progress.abilityLevel + 1) * (progress.abilityLevel + 1);
    public float AbilityRemaining => miningInput != null ? miningInput.AbilityRemaining : 0f;
    public float ChargeProgress => miningInput != null ? miningInput.ChargeProgress : 0f;

    public override void ConfigureLocalServices(LocalGameServicesBuilder services)
    {
        services.Mining = new DigThroughDisabledMiningService();
        services.BlockBreaking = new DigThroughDisabledBlockBreakService();
    }

    public override void PrepareWorld(World targetWorld)
    {
        progress = Load();
        if (DigThroughBrokenBlocks.TryLoadOrMigrate(store, out DigThroughBrokenBlocks mask))
        {
            brokenBlocks = mask;
            generator.UseBrokenBlocks(mask);
            targetWorld.ConfigureLocalChunkPersistence(false);
        }
        targetWorld.ConfigureLocalGenerator(generator);
        targetWorld.ConfigureLocalSpawn(DigThroughWalls.Levels[progress.wall].Spawn);
    }

    public override void Start(GameModeContext context)
    {
        world = context.World;
        player = context.Player;
        inventory = context.Inventory;
        motor = player.GetComponent<PlayerMotor>();
        if (progress == null) progress = Load();
        if (!DigThroughWalls.ContainsCorridorPlayer(player.Position))
            player.transform.position = CurrentWall.Spawn;
        world.UpdateLocalSpawn(CurrentWall.Spawn);
        if (brokenBlocks == null) corridorRepair = new DigThroughCorridorRepair(world);
        if (motor != null) motor.enabled = false;
        EquipTool();
        damage = new DigThroughBlockDamageService(world, player.transform);
        damage.BlockDestroyed += OnBlockDestroyed;
        miningInput = player.gameObject.AddComponent<DigThroughMiningInput>();
        miningInput.Initialize(this, damage, world, player, player.GetComponent<BlockTargetingController>());
        hud = context.Ui.gameObject.AddComponent<DigThroughHud>();
        hud.Initialize(this, player.InputReader, context.Ui.Hud, context.Ui.InputCoordinator);
        nextSaveAt = Time.unscaledTime + 5f;
    }

    public override void Tick(float deltaSeconds)
    {
        corridorRepair?.Tick();
        if (player != null && !progress.completed &&
            player.Position.z >= CurrentWall.WallEndZ + 1f)
            AdvanceWall();
        if (dirty && Time.unscaledTime >= nextSaveAt) Save();
        if (player == null) return;
        Vector3Int floor = new Vector3Int(Mathf.FloorToInt(player.Position.x),
            DigThroughWalls.FloorY, Mathf.FloorToInt(player.Position.z));
        if (world.GetVoxel(floor) != (ushort)Items.Stone)
        {
            if (motor != null) motor.enabled = false;
            return;
        }
        if (motor != null && !motor.enabled) motor.enabled = true;
        if (player != null && player.Position.y < DigThroughWalls.FloorY - 8)
            MovePlayer(CurrentWall.Spawn);
    }

    private void OnBlockDestroyed(int wall, BlockPosition cell, Items block, int reward)
    {
        if (wall > progress.wall) return;
        brokenBlocks?.MarkBroken(cell);
        progress.coins = Mathf.Min(int.MaxValue - reward, progress.coins) + reward;
        if (wall == progress.wall) progress.destroyed++;
        dirty = true;
        hud?.ShowReward(reward);
        hud?.Refresh();
    }

    public bool BuyDamage() => progress.damageLevel < 50 && Buy(DamageCost, () => progress.damageLevel++);
    public bool BuySpeed() => progress.speedLevel < 8 && Buy(SpeedCost, () => progress.speedLevel++);
    public bool BuyAbility() => progress.wall > 0 && progress.abilityLevel < 10 &&
        Buy(AbilityCost, () => progress.abilityLevel++);

    private bool Buy(int cost, Action apply)
    {
        if (progress.completed || progress.coins < cost) return false;
        progress.coins -= cost;
        apply();
        dirty = true;
        Save();
        hud?.Refresh();
        return true;
    }

    private void AdvanceWall()
    {
        if (progress.wall + 1 >= DigThroughWalls.Levels.Length)
            progress.completed = true;
        else
        {
            progress.wall++;
            progress.damageLevel = progress.speedLevel = progress.abilityLevel = 0;
            progress.destroyed = 0;
            world.UpdateLocalSpawn(CurrentWall.Spawn);
            EquipTool();
        }
        dirty = true;
        miningInput?.ResetForWall();
        Save();
        hud?.Refresh();
    }

    private DigThroughProgress Load()
    {
        if (!store.HasKey(SaveKey)) return new DigThroughProgress();
        try
        {
            DigThroughProgress loaded = JsonUtility.FromJson<DigThroughProgress>(store.GetString(SaveKey));
            if (loaded == null || loaded.version != 1) return new DigThroughProgress();
            loaded.wall = Mathf.Clamp(loaded.wall, 0, DigThroughWalls.Levels.Length - 1);
            loaded.coins = Mathf.Max(0, loaded.coins);
            loaded.damageLevel = Mathf.Clamp(loaded.damageLevel, 0, 50);
            loaded.speedLevel = Mathf.Clamp(loaded.speedLevel, 0, 8);
            loaded.abilityLevel = Mathf.Clamp(loaded.abilityLevel, 0, 10);
            loaded.destroyed = Mathf.Max(0, loaded.destroyed);
            return loaded;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("Dig Through progress was ignored: " + exception.Message);
            return new DigThroughProgress();
        }
    }

    private void Save()
    {
        if (world == null || progress == null) return;
        world.FlushOfflineState();
        if (brokenBlocks != null) store.SetString(DigThroughBrokenBlocks.SaveKey, brokenBlocks.Encode());
        store.SetString(SaveKey, JsonUtility.ToJson(progress));
        store.Save();
        dirty = false;
        nextSaveAt = Time.unscaledTime + 5f;
    }

    private void MovePlayer(Vector3 position)
    {
        if (motor != null) motor.ApplyAuthoritativePosition(position);
        else if (player != null) player.transform.position = position;
    }

    private void EquipTool()
    {
        if (inventory == null) return;
        Items tool = progress.wall == 0 ? Items.StonePickaxe :
            progress.wall == 1 ? Items.IronPickaxe : Items.DiamondPickaxe;
        inventory.ClearInventory();
        inventory.Add(tool);
        inventory.SelectSlot(0);
    }

    public override void Dispose()
    {
        // Returning to the menu must keep the latest position even without a recent purchase or block break.
        if (world != null && progress != null) Save();
        if (damage != null) damage.BlockDestroyed -= OnBlockDestroyed;
        if (miningInput != null) Object.Destroy(miningInput);
        if (hud != null) Object.Destroy(hud);
        damage = null; miningInput = null; hud = null; corridorRepair = null;
        brokenBlocks = null;
        world = null; player = null; motor = null; inventory = null;
    }
}

public sealed class DigThroughDisabledMiningService : ILocalMiningService
{
    public MiningRuleResult Resolve(BlockType block, Items heldItem, ItemComponents components) =>
        new MiningRuleResult(false, false, float.PositiveInfinity);
}

public sealed class DigThroughDisabledBlockBreakService : ILocalBlockBreakService
{
    public void Break(World world, Vector3Int position, Items block, BlockType definition,
        Items heldItem, bool creative) { }
}
#endif
