using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class OfflineGameSession : IGameSession, IInventorySession, ICraftingStationAvailability, ILocalLifeActions, ILocalSaturationActions, IFurnaceStateSource, IDoorActions, IDynamiteActions, ILegacyInventoryOverflowSink
{
    private const string StarterGrantedKey = "OfflineStarterGrantedV2";
    private const string ContainerSaveKey = "OfflineContainersV1";
    private const string LifeSaveKey = "OfflineLifeV1";
    private const float ContainerReach = 8.5f;
    private const double MaxFurnaceCatchUpMs = 4d * 60d * 60d * 1000d;
    private const int MaxFurnaceCompletionsPerAdvance = 4096;
    private const double FurnaceProgressSaveIntervalMs = 5000d;
    private const float MiningReach = 8.5f;
    [Serializable] private sealed class ContainerSaveData { public ContainerSaveRecord[] containers; }
    [Serializable] private sealed class LifeSaveData { public int health = 20; public float saturation = 20f; public bool alive = true; public string respawnAt = "0"; }
    [Serializable] private sealed class ContainerSaveRecord
    {
        public byte kind; public uint id; public bool hasPosition; public int x; public int y; public int z;
        public InventoryItem[] slots;
        public FurnaceSaveState furnace;
    }
    [Serializable] private sealed class FurnaceSaveState
    {
        public double burnRemainingMs; public double burnTotalMs; public double cookProgressMs; public double cookTotalMs;
        public string activeRecipeKey; public double lastUpdatedAtMs;
    }
    private readonly World world;
    private readonly LocalGameServices services;
    public ILocalMiningService MiningService => services.Mining;
    // Confirmed mined primary cells only; explosions have a separate path.
    public event Action<LocalBlockDestroyed> BlockDestroyed;
    private readonly Dictionary<Vector3Int, double> armedDynamite = new Dictionary<Vector3Int, double>();
    private BlockPosition activePosition;
    private ushort activeExpectedVoxel;
    private double activeBreakStartedAt;
    private float activeRequiredBreakDuration;
    private bool hasActiveBreak;
    private readonly Func<double> realtimeSeconds;
    private readonly ItemContainerModel playerInventory;
    private int selectedSlot;
    private bool alive = true;
    private int health = 20;
    private float saturation = 20f;
    private ushort activeFoodItemId;
    private double activeFoodStartedAt;
    private long respawnAtUnixMilliseconds;
    private readonly Dictionary<uint, BlockPosition> openBlockContainers = new Dictionary<uint, BlockPosition>();
    private readonly Dictionary<uint, BlockPosition> blockContainerPositions = new Dictionary<uint, BlockPosition>();
    private readonly Dictionary<uint, FurnaceSaveState> furnaces = new Dictionary<uint, FurnaceSaveState>();
    private readonly HashSet<uint> activeFurnaces = new HashSet<uint>();
    private bool furnaceProgressDirty;
    private double lastFurnaceProgressSaveAt;

    public event Action<BlockChangedEvent> BlockChanged;
    public event Action<int, InventorySlotState> SlotChanged;
    public event Action<int> SelectedSlotChanged;
    // Remote-entity replication is not available in an offline session.
    public event Action<EntityStateEvent> EntityStateChanged { add { } remove { } }
    public event Action<uint> EntityRemoved { add { } remove { } }
    public event Action<EntityDamagedEvent> EntityDamaged { add { } remove { } }
    public event Action<EntityRespawnedEvent> EntityRespawned;
    public event Action<EntityPositionCorrectionEvent> EntityPositionCorrected { add { } remove { } }
    public event Action<EntityEquipmentEvent> EntityEquipmentChanged { add { } remove { } }
    public event Action<EntityHealthEvent> EntityHealthChanged;
    public event Action<SessionActionRejectedEvent> ActionRejected { add { } remove { } }
    public event Action<ContainerAddress> ContainerOpened;
    public event Action<ContainerAddress> ContainerClosed;
    // Offline drops are spawned and collected directly by World, without network entity IDs.
    public event Action<DropEntityEvent> DropSpawned { add { } remove { } }
    public event Action<uint> DropRemoved { add { } remove { } }
    public event Action<DropMotionEvent> DropMotionChanged { add { } remove { } }
    public event Action<DropPickupEvent> DropPickedUp { add { } remove { } }
    public event Action<FurnaceStateEvent> FurnaceStateChanged;
    public event Action<SaturationChangedEvent> SaturationChanged;
    public event Action<BlockPosition> DynamitePlaced;
    public uint LocalEntityId => 0;
    public IInventorySession Inventory => this;
    public ContainerCollection Containers { get; } = new ContainerCollection();
    public int SlotCount => PlayerInventoryLayout.TotalSlotCount;
    public int SelectedSlot => selectedSlot;
    public bool IsServerAuthoritative => false;
    public float Saturation => saturation;
    public float MaximumSaturation => 20f;

    public OfflineGameSession(World world, Func<double> realtimeSeconds = null, LocalGameServices services = null)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.services = services ?? new LocalGameServicesBuilder().Build();
        this.realtimeSeconds = realtimeSeconds ?? (() => Time.realtimeSinceStartupAsDouble);
        playerInventory = Containers.Open(ContainerAddress.PlayerInventory, SlotCount, false);
        Containers.Open(new ContainerAddress(ContainerKind.PlayerEquipment, 0), 4, false,
            new SlotContainerRules(CanInsertEquipment));
        playerInventory.SlotChanged += OnPlayerInventorySlotChanged;
        LoadPersistentContainers();
        LoadLife();
    }

    public SessionActionResult StartBreaking(StartBreakingCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        Transform player = world.Player;
        Vector3Int position = command.Position.ToVector3Int();
        ushort voxel = world.GetVoxel(position);
        Items block = (Items)VoxelUtils.GetBlockID(voxel);
        if (player == null || world.GetChunkFromVector3(position) == null || block == Items.Empty ||
            (!creative && block == Items.Bedrock) || !BlockRegistry.Types.TryGetValue(block, out BlockType blockType) ||
            !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y + 1.62f,
                player.position.z, command.Position, MiningReach))
            return SessionActionResult.Rejected(SessionRejectionReason.OutOfRange);
        Items heldItem = (Items)playerInventory.GetSlot(selectedSlot).ItemId;
        MiningRuleResult mining = services.Mining.Resolve(blockType, heldItem,
            playerInventory.GetItem(selectedSlot)?.Components);
        if (!creative && float.IsInfinity(mining.RequiredBreakDuration))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        activePosition = command.Position;
        activeExpectedVoxel = voxel;
        activeRequiredBreakDuration = creative ? 0f : mining.RequiredBreakDuration;
        activeBreakStartedAt = realtimeSeconds();
        hasActiveBreak = true;
        return SessionActionResult.Applied();
    }

    public SessionActionResult CancelBreaking()
    {
        hasActiveBreak = false;
        return SessionActionResult.Applied();
    }

    public SessionActionResult CompleteBreaking(CompleteBreakingCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        if (!hasActiveBreak || !activePosition.Equals(command.Position))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);

        var worldPosition = command.Position.ToVector3Int();
        ushort voxel = world.GetVoxel(worldPosition);
        Items block = (Items)VoxelUtils.GetBlockID(voxel);
        Transform player = world.Player;
        if (voxel != activeExpectedVoxel || block == Items.Empty ||
            !BlockRegistry.Types.TryGetValue(block, out BlockType blockType) || player == null ||
            !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y + 1.62f,
                player.position.z, command.Position, MiningReach))
        {
            hasActiveBreak = false;
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        }

        if (world.GetChunkFromVector3(worldPosition) == null)
        {
            hasActiveBreak = false;
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        }

        InventoryItem selectedItem = playerInventory.GetItem(selectedSlot);
        MiningRuleResult mining = services.Mining.Resolve(blockType, selectedItem?.Item ?? Items.Empty,
            selectedItem?.Components);
        if (!creative && realtimeSeconds() - activeBreakStartedAt < MiningRules.MinimumAcceptedDuration(
                Mathf.Max(activeRequiredBreakDuration, mining.RequiredBreakDuration)))
            return SessionActionResult.Rejected(SessionRejectionReason.TooFast);

        hasActiveBreak = false;
        return BreakBlockAt(command.Position, worldPosition, voxel, block, blockType,
            selectedItem?.Item ?? Items.Empty, creative);
    }

    public int BreakCreativeArea(BlockPosition center)
    {
        if (!alive || DebugMenu.Instance == null || !DebugMenu.Instance.IsCreativeAreaBreakActive) return 0;
        Transform player = world.Player;
        Vector3Int origin = center.ToVector3Int();
        if (player == null || !world.IsVoxelInWorld(origin) || world.GetChunkFromVector3(origin) == null ||
            world.GetVoxel(origin) == 0 ||
            !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y + 1.62f,
                player.position.z, center, MiningReach)) return 0;

        hasActiveBreak = false;
        int removed = 0;
        for (int y = origin.y - 2; y <= origin.y + 2; y++)
        for (int x = origin.x - 2; x <= origin.x + 2; x++)
        for (int z = origin.z - 2; z <= origin.z + 2; z++)
        {
            Vector3Int position = new Vector3Int(x, y, z);
            if (!world.IsVoxelInWorld(position) || world.GetChunkFromVector3(position) == null) continue;
            ushort voxel = world.GetVoxel(position);
            Items block = (Items)VoxelUtils.GetBlockID(voxel);
            if (block == Items.Empty || !BlockRegistry.Types.TryGetValue(block, out BlockType blockType)) continue;
            BlockPosition blockPosition = new BlockPosition(x, y, z);
            if (BreakBlockAt(blockPosition, position, voxel, block, blockType, Items.Empty, true).IsApplied)
                removed++;
        }
        return removed;
    }

    private SessionActionResult BreakBlockAt(BlockPosition blockPosition, Vector3Int worldPosition, ushort voxel,
        Items block, BlockType blockType, Items heldItem, bool creative)
    {
        if (block == Items.Chest || block == Items.Furnace)
            SpillAndRemoveContainer(worldPosition, block == Items.Furnace ? ContainerKind.Furnace : ContainerKind.Chest);
        Vector3Int pairedDoor = worldPosition + (VoxelUtils.GetBlockState(voxel) % 8 >= 4 ? Vector3Int.down : Vector3Int.up);
        byte pairedState = VoxelUtils.GetBlockState(voxel);
        bool hasPairedDoor = block == Items.OakDoor &&
            world.GetVoxel(pairedDoor) == VoxelUtils.ComposeVoxel((byte)Items.OakDoor, (byte)(pairedState ^ 4));
        services.BlockBreaking.Break(world, worldPosition, block, blockType, heldItem, creative);
        if (hasPairedDoor)
        {
            Chunk pairedChunk = world.GetChunkFromVector3(pairedDoor);
            pairedChunk?.EditVoxelWithState(pairedDoor, Items.Empty, 0);
            BlockChanged?.Invoke(new BlockChangedEvent(new BlockPosition(pairedDoor.x, pairedDoor.y, pairedDoor.z), 0));
        }
        ushort resultingVoxel = world.GetVoxel(worldPosition);
        BlockChanged?.Invoke(new BlockChangedEvent(blockPosition, resultingVoxel));
        if (resultingVoxel == 0 && voxel != 0)
            BlockDestroyed?.Invoke(new LocalBlockDestroyed(blockPosition, voxel, heldItem, creative));
        return resultingVoxel != voxel
            ? SessionActionResult.Applied()
            : SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
    }

    public SessionActionResult PlaceBlock(PlaceBlockCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        Vector3Int position = command.Position.ToVector3Int();
        if (command.Voxel == 0 || VoxelUtils.GetBlockID(command.Voxel) == (byte)Items.Dynamite ||
            armedDynamite.ContainsKey(position) || world.GetVoxel(position) != 0)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        byte blockId = VoxelUtils.GetBlockID(command.Voxel);
        byte state = VoxelUtils.GetBlockState(command.Voxel);
        if (!BlockRegistry.Types.TryGetValue((Items)blockId, out BlockType block) ||
            !BlockPlacementStateIsValid(block, state))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        Transform player = world.Player;
        if (player != null && BlockInteractionRules.BlockIntersectsPlayer(command.Position,
                player.position.x, player.position.y, player.position.z))
            return SessionActionResult.Rejected(SessionRejectionReason.Collision);
        Chunk chunk = world.GetChunkFromVector3(position);
        Vector3Int upperDoor = position + Vector3Int.up;
        Chunk upperChunk = blockId == (byte)Items.OakDoor ? world.GetChunkFromVector3(upperDoor) : null;
        if (blockId == (byte)Items.OakDoor && (position.y >= 126 || upperChunk == null ||
            world.GetVoxel(upperDoor) != 0 || (player != null &&
            BlockInteractionRules.BlockIntersectsPlayer(new BlockPosition(upperDoor.x, upperDoor.y, upperDoor.z),
                player.position.x, player.position.y, player.position.z))))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        InventorySlotState selected = playerInventory.GetSlot(selectedSlot);
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        if (chunk == null || selected.ItemId != blockId || selected.Count == 0 ||
            (!creative && !playerInventory.TryConsume(selectedSlot)))
            return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
        chunk.EditVoxelWithState(position, (Items)blockId, state);
        BlockChanged?.Invoke(new BlockChangedEvent(command.Position, command.Voxel));
        if (upperChunk != null)
        {
            byte upperState = (byte)(state | 4);
            upperChunk.EditVoxelWithState(upperDoor, Items.OakDoor, upperState);
            BlockChanged?.Invoke(new BlockChangedEvent(new BlockPosition(upperDoor.x, upperDoor.y, upperDoor.z),
                VoxelUtils.ComposeVoxel((byte)Items.OakDoor, upperState)));
        }
        return SessionActionResult.Applied();
    }

    public SessionActionResult UseDynamite(BlockPosition position)
    {
        Vector3Int cell = position.ToVector3Int();
        Transform player = world.Player;
        InventorySlotState selected = playerInventory.GetSlot(selectedSlot);
        if (!alive || player == null || selected.ItemId != (ushort)Items.Dynamite || selected.Count == 0 ||
            !world.IsVoxelInWorld(cell) || world.GetChunkFromVector3(cell) == null ||
            world.GetVoxel(cell) != 0 || armedDynamite.ContainsKey(cell) ||
            !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y + 1.62f,
                player.position.z, position, MiningReach) ||
            BlockInteractionRules.BlockIntersectsPlayer(position, player.position.x, player.position.y, player.position.z))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        bool hasSupport = false;
        foreach (Vector3Int direction in new[] { Vector3Int.up, Vector3Int.down, Vector3Int.left,
                     Vector3Int.right, Vector3Int.forward, Vector3Int.back })
            hasSupport |= world.GetVoxel(cell + direction) != 0;
        if (!hasSupport || !playerInventory.TryConsume(selectedSlot))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        armedDynamite.Add(cell, realtimeSeconds() + 3d);
        DynamitePlaced?.Invoke(position);
        return SessionActionResult.Applied();
    }

    public void DetonateDynamite(BlockPosition position)
    {
        Vector3Int cell = position.ToVector3Int();
        if (!armedDynamite.TryGetValue(cell, out double fuseAt) || realtimeSeconds() < fuseAt) return;
        armedDynamite.Remove(cell);
        Vector3 center = (Vector3)cell + Vector3.one * .5f;
        Transform player = world.Player;
        if (player != null)
        {
            float distance = Vector3.Distance(center, player.position + Vector3.up);
            if (distance < 6f)
            {
                Player body = player.GetComponent<Player>();
                if (body != null)
                    body.TakeDamage(Mathf.CeilToInt(16f * (1f - distance / 6f)),
                        (player.position - center).normalized, DamageType.Physical);
            }
        }
        HashSet<Vector3Int> targets = OfflineExplosionRayMarcher.Calculate(world, center, 4f);
        // Door halves form one block for destruction, including when only one half meets a ray.
        foreach (Vector3Int target in new List<Vector3Int>(targets))
        {
            ushort voxel = world.GetVoxel(target);
            if (VoxelUtils.GetBlockID(voxel) != (byte)Items.OakDoor) continue;
            byte state = VoxelUtils.GetBlockState(voxel);
            Vector3Int paired = target + ((state & 4) != 0 ? Vector3Int.down : Vector3Int.up);
            if (world.IsVoxelInWorld(paired) &&
                world.GetVoxel(paired) == VoxelUtils.ComposeVoxel((byte)Items.OakDoor, (byte)(state ^ 4)))
                targets.Add(paired);
        }
        foreach (Vector3Int target in targets)
        {
            byte blockId = VoxelUtils.GetBlockID(world.GetVoxel(target));
            if (blockId <= (byte)Items.Bedrock) continue;
            Chunk chunk = world.GetChunkFromVector3(target);
            if (chunk == null) continue;
            if (blockId == (byte)Items.Chest) SpillAndRemoveContainer(target, ContainerKind.Chest);
            if (blockId == (byte)Items.Furnace) SpillAndRemoveContainer(target, ContainerKind.Furnace);
            chunk.EditVoxelWithState(target, Items.Empty, 0);
            BlockChanged?.Invoke(new BlockChangedEvent(new BlockPosition(target.x, target.y, target.z), 0));
        }
    }

    public SessionActionResult UseDoor(BlockPosition position)
    {
        if (!alive || world.Player == null) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        Vector3Int target = position.ToVector3Int();
        ushort voxel = world.GetVoxel(target);
        if (VoxelUtils.GetBlockID(voxel) != (byte)Items.OakDoor ||
            !BlockInteractionRules.IsWithinReach(world.Player.position.x, world.Player.position.y + 1.62f,
                world.Player.position.z, position, MiningReach))
            return SessionActionResult.Rejected(SessionRejectionReason.OutOfRange);
        byte state = VoxelUtils.GetBlockState(voxel);
        Vector3Int paired = target + ((state & 4) != 0 ? Vector3Int.down : Vector3Int.up);
        ushort pairedVoxel = world.GetVoxel(paired);
        if (pairedVoxel != VoxelUtils.ComposeVoxel((byte)Items.OakDoor, (byte)(state ^ 4)))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        Chunk chunk = world.GetChunkFromVector3(target);
        Chunk pairedChunk = world.GetChunkFromVector3(paired);
        if (chunk == null || pairedChunk == null) return SessionActionResult.Rejected(SessionRejectionReason.OutOfRange);
        byte toggled = (byte)(state ^ 8);
        byte pairedToggled = (byte)(VoxelUtils.GetBlockState(pairedVoxel) ^ 8);
        chunk.EditVoxelWithState(target, Items.OakDoor, toggled);
        pairedChunk.EditVoxelWithState(paired, Items.OakDoor, pairedToggled);
        BlockChanged?.Invoke(new BlockChangedEvent(position, VoxelUtils.ComposeVoxel((byte)Items.OakDoor, toggled)));
        BlockChanged?.Invoke(new BlockChangedEvent(new BlockPosition(paired.x, paired.y, paired.z),
            VoxelUtils.ComposeVoxel((byte)Items.OakDoor, pairedToggled)));
        return SessionActionResult.Applied();
    }

    private static bool BlockPlacementStateIsValid(BlockType block, byte state)
    {
        switch (block.PlacementMode)
        {
            case BlockPlacementMode.HorizontalFacing: return state < 4;
            case BlockPlacementMode.Axis: return state < 3;
            default: return state == 0;
        }
    }

    public InventorySlotState GetSlot(int slot)
    {
        return playerInventory.TryGetSlot(slot, out InventorySlotState state) ? state : default;
    }

    public ItemComponents GetSlotComponents(int slot) => playerInventory.GetItem(slot)?.Components;

    private void OnPlayerInventorySlotChanged(ItemContainerModel container, int slot)
    {
        if (ReferenceEquals(container, playerInventory))
            SlotChanged?.Invoke(slot, playerInventory.GetSlot(slot));
    }

    public void SelectSlot(int slot)
    {
        if (slot < 0 || slot >= 6)
            return;
        selectedSlot = slot;
        SelectedSlotChanged?.Invoke(slot);
    }

    public SessionActionResult StartEating(StartEatingCommand command)
    {
        if (!alive || saturation >= MaximumSaturation || !TryGetFoodValue(command.ItemId, out _))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        InventorySlotState selected = GetSlot(selectedSlot);
        if (selected.ItemId != command.ItemId || selected.Count == 0)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        activeFoodItemId = command.ItemId;
        activeFoodStartedAt = realtimeSeconds();
        return SessionActionResult.Applied();
    }

    public SessionActionResult CancelEating()
    {
        activeFoodItemId = 0;
        return SessionActionResult.Applied();
    }

    public SessionActionResult CompleteEating(StartEatingCommand command)
    {
        if (activeFoodItemId == 0 || activeFoodItemId != command.ItemId ||
            realtimeSeconds() - activeFoodStartedAt < 1.35d)
            return SessionActionResult.Rejected(SessionRejectionReason.TooFast);
        activeFoodItemId = 0;
        InventorySlotState selected = GetSlot(selectedSlot);
        if (!alive || saturation >= MaximumSaturation || selected.ItemId != command.ItemId || selected.Count == 0 ||
            !TryGetFoodValue(command.ItemId, out float food) || !playerInventory.TryConsume(selectedSlot))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        saturation = Mathf.Min(MaximumSaturation, saturation + food);
        SaveLife();
        SaturationChanged?.Invoke(new SaturationChangedEvent(saturation, MaximumSaturation));
        return SessionActionResult.Applied();
    }

    public bool TrySpendLocalSaturation(float amount)
    {
        if (!alive || amount <= 0f || saturation <= 0f) return false;
        saturation = Mathf.Max(0f, saturation - amount);
        SaveLife();
        SaturationChanged?.Invoke(new SaturationChangedEvent(saturation, MaximumSaturation));
        return true;
    }

    private static bool TryGetFoodValue(ushort itemId, out float value)
    {
        foreach (ItemContentDefinition item in ContentCatalog.Document.items)
            if (item.id == itemId && item.food > 0)
            {
                value = item.food;
                return true;
            }
        value = 0f;
        return false;
    }

    public SessionActionResult MoveItem(ContainerMoveCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (!ValidateContainerMove(command))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (!Containers.TryGet(command.Source.Container, out ItemContainerModel source) ||
            !Containers.TryGet(command.Destination.Container, out ItemContainerModel destination))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if ((command.SourceRevision != uint.MaxValue && command.SourceRevision != source.Revision) ||
            (command.DestinationRevision != uint.MaxValue && command.DestinationRevision != destination.Revision))
            return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
        Func<Items, int> maxStack = item => ItemRegistry.Types.TryGetValue(item, out ItemType type)
            ? type.MaxStackSize : StackTypes.Default;
        bool moved = false;
        if (command.Operation == ContainerMoveOperation.QuickMove)
        {
            InventoryItem moving = source.GetItem(command.Source.Slot);
            if (moving != null)
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int slot = 0; slot < destination.SlotCount; slot++)
                    {
                        InventoryItem target = destination.GetItem(slot);
                        bool matching = target != null && target.Item == moving.Item;
                        if ((pass == 0) != matching) continue;
                        moved = source.TryMoveTo(destination, command.Source.Slot, slot, 0, maxStack) || moved;
                    }
            }
        }
        else moved = source.TryMoveTo(destination, command.Source.Slot, command.Destination.Slot, command.Count, maxStack);
        if (moved)
        {
            UpdateFurnaceActivity(command.Source.Container);
            UpdateFurnaceActivity(command.Destination.Container);
            SavePersistentContainers();
        }
        return moved ? SessionActionResult.Applied() : SessionActionResult.Rejected(SessionRejectionReason.Conflict);
    }

    public SessionActionResult DropSelectedItem(DropSelectedItemCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        InventoryItem selected = playerInventory.GetItem(selectedSlot);
        if (selected == null || selected.Item == Items.Empty || selected.Count <= 0)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        int count = command.DropAll ? selected.Count : 1;
        var dropped = new InventoryItem
        {
            Item = selected.Item,
            Count = count,
            Attributes = selected.Attributes == null
                ? new Dictionary<string, object>()
                : new Dictionary<string, object>(selected.Attributes)
        };
        if (!playerInventory.TryConsume(selectedSlot, count))
            return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
        Vector3 origin = new Vector3(command.Origin.X, command.Origin.Y, command.Origin.Z);
        Vector3 direction = new Vector3(command.Direction.X, command.Direction.Y, command.Direction.Z).normalized;
        world.GenerateBlock(dropped, origin + direction * 1.2f, true, "", true, false);
        return SessionActionResult.Applied();
    }

    public SessionActionResult OpenContainer(ContainerAddress address)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (address.Kind != ContainerKind.Chest && address.Kind != ContainerKind.Furnace)
            return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
        if (Containers.TryGet(address, out _)) { ContainerOpened?.Invoke(address); return SessionActionResult.Applied(); }
        IContainerRules rules = address.Kind == ContainerKind.Furnace
            ? new FurnaceContainerRules(item => FurnaceCatalog.TryGetRecipe(item.Item, out _), item => FurnaceCatalog.TryGetFuel(item.Item, out _))
            : UnrestrictedContainerRules.Instance;
        ItemContainerModel container = Containers.Open(address, address.Kind == ContainerKind.Furnace ? 3 : 18, false, rules);
        if (address.Kind == ContainerKind.Furnace && !furnaces.ContainsKey(address.Id))
            furnaces[address.Id] = new FurnaceSaveState { lastUpdatedAtMs = realtimeSeconds() * 1000d };
        ContainerOpened?.Invoke(container.Address);
        return SessionActionResult.Applied();
    }

    public bool TryDropLegacyInventoryOverflow(InventoryItem item)
    {
        Transform player = world.Player;
        if (item == null || item.Count <= 0 || player == null) return false;
        world.GenerateBlock(item, player.position + Vector3.up * .5f, true, "", true, false);
        return true;
    }

    public SessionActionResult OpenBlockContainer(BlockPosition position)
    {
        Transform player = world.Player;
        if (player == null || !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y,
                player.position.z, position, ContainerReach) ||
            (VoxelUtils.GetBlockID(world.GetVoxel(position.ToVector3Int())) != (byte)Items.Chest &&
             VoxelUtils.GetBlockID(world.GetVoxel(position.ToVector3Int())) != (byte)Items.Furnace))
            return SessionActionResult.Rejected(SessionRejectionReason.OutOfRange);
        uint id = ResolveBlockContainerId(position);
        Items block = (Items)VoxelUtils.GetBlockID(world.GetVoxel(position.ToVector3Int()));
        SessionActionResult result = OpenContainer(new ContainerAddress(block == Items.Furnace ? ContainerKind.Furnace : ContainerKind.Chest, id));
        if (result.IsAccepted) openBlockContainers[id] = position;
        return result;
    }

    public SessionActionResult CloseContainer(ContainerAddress address)
    {
        if (address.Kind == ContainerKind.Chest || address.Kind == ContainerKind.Furnace)
        {
            if (!Containers.TryGet(address, out _)) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
            SavePersistentContainers();
            openBlockContainers.Remove(address.Id);
            ContainerClosed?.Invoke(address);
            return SessionActionResult.Applied();
        }
        if (!Containers.Close(address)) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        ContainerClosed?.Invoke(address);
        return SessionActionResult.Applied();
    }

    public void Dispose()
    {
        FlushFurnacePersistence();
    }

    public SessionActionResult Start() => SessionActionResult.Applied();
    public SessionActionResult Disconnect() => SessionActionResult.Applied();
    public SessionActionResult Reconnect() => SessionActionResult.Applied();
    public SessionActionResult AttackEntity(AttackEntityCommand command) =>
        SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
    public SessionActionResult CraftItem(CraftItemCommand command)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (string.IsNullOrWhiteSpace(command.RecipeId) || command.Count == 0 || command.Count > 64)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        RecipeContentDefinition recipe = null;
        foreach (RecipeContentDefinition candidate in ContentCatalog.Document.recipes)
            if (candidate.key == command.RecipeId) { recipe = candidate; break; }
        if (recipe == null) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        var required = new Dictionary<Items, int>();
        foreach (RecipeIngredientContentDefinition ingredient in recipe.ingredients)
        {
            Items item = (Items)ingredient.itemId;
            required.TryGetValue(item, out int existing);
            required[item] = existing + ingredient.count * command.Count;
        }
        foreach (KeyValuePair<Items, int> entry in required)
            if (Count(entry.Key) < entry.Value) return SessionActionResult.Rejected(SessionRejectionReason.Conflict);

        var snapshot = new InventoryItem[playerInventory.SlotCount];
        for (int slot = 0; slot < snapshot.Length; slot++) snapshot[slot] = playerInventory.GetItem(slot);
        foreach (KeyValuePair<Items, int> entry in required) Consume(entry.Key, entry.Value);
        var result = new InventoryItem { Item = (Items)recipe.result.itemId, Count = recipe.result.count * command.Count };
        bool added = playerInventory.TryAdd(result, item => ItemRegistry.Types.TryGetValue(item, out ItemType type)
            ? type.MaxStackSize : StackTypes.Default);
        if (added) return SessionActionResult.Applied();
        playerInventory.ReplaceLocal(snapshot);
        return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
    }

    public bool CanUseCraftingStation(string station) => true;

    public void EnsureStarterLoadout()
    {
        if (services.SessionStore.GetInt(StarterGrantedKey, 0) != 0) return;
        bool empty = true;
        for (int slot = 0; slot < playerInventory.SlotCount; slot++)
            empty &= playerInventory.GetSlot(slot).ItemId == 0;
        if (empty)
        {
            playerInventory.TryAdd(new InventoryItem { Item = Items.StonePickaxe, Count = 1 }, ResolveMaxStack);
            playerInventory.TryAdd(new InventoryItem { Item = Items.StoneSword, Count = 1 }, ResolveMaxStack);
            playerInventory.TryAdd(new InventoryItem { Item = Items.Bread, Count = 16 }, ResolveMaxStack);
        }
        services.SessionStore.SetInt(StarterGrantedKey, 1);
        services.SessionStore.Save();
    }

    public SessionActionResult ApplyLocalDeath(Float3 position)
    {
        if (!alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        alive = false;
        health = 0;
        respawnAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3000;
        Vector3 origin = new Vector3(position.X, position.Y, position.Z);
        if (ProductSettings.OfflineDeathDropsEnabled)
        {
            for (int slot = 3; slot < playerInventory.SlotCount; slot++)
                SpillSlot(playerInventory, slot, origin, .5f);
            if (Containers.TryGet(new ContainerAddress(ContainerKind.PlayerEquipment, 0), out ItemContainerModel equipment))
                for (int slot = 0; slot < equipment.SlotCount; slot++)
                    SpillSlot(equipment, slot, origin, .25f);
        }
        SaveLife();
        return SessionActionResult.Applied();
    }

    public SessionActionResult RespawnLocal()
    {
        if (alive) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        alive = true;
        health = 20;
        saturation = MaximumSaturation;
        respawnAtUnixMilliseconds = 0;
        SaveLife();
        SaturationChanged?.Invoke(new SaturationChangedEvent(saturation, MaximumSaturation));
        Vector3 spawn = World.Instance != null ? World.Instance.OfflineSafeSpawnPosition : VoxelData.OfflineDefaultSpawnPosition;
        EntityRespawned?.Invoke(new EntityRespawnedEvent(LocalEntityId, new Float3(spawn.x, spawn.y, spawn.z), 20));
        return SessionActionResult.Applied();
    }

    /// <summary>Advances only placed furnace containers. Called by a lightweight runtime driver, not by world block ticks.</summary>
    public void AdvanceFurnaces()
    {
        double now = realtimeSeconds() * 1000d;
        bool persistentChange = false;
        bool criticalChange = false;
        foreach (uint furnaceId in new List<uint>(activeFurnaces))
        {
            if (!furnaces.TryGetValue(furnaceId, out FurnaceSaveState state) ||
                !Containers.TryGet(new ContainerAddress(ContainerKind.Furnace, furnaceId), out ItemContainerModel container))
            {
                activeFurnaces.Remove(furnaceId);
                continue;
            }
            if (state.lastUpdatedAtMs <= 0d) { state.lastUpdatedAtMs = now; continue; }
            double elapsed = Math.Min(MaxFurnaceCatchUpMs, Math.Max(0d, now - state.lastUpdatedAtMs));
            state.lastUpdatedAtMs = now;
            var slots = new InventoryItem[3];
            for (int slot = 0; slot < slots.Length; slot++) slots[slot] = container.GetItem(slot);
            bool changed = false;
            bool slotsChanged = false;
            int completions = 0;
            bool firstPass = true;
            // Work is proportional to actual smelts, not driver ticks. This is
            // deliberately equivalent to the server's bounded elapsed-time model.
            while ((elapsed > 0d || firstPass) && completions < MaxFurnaceCompletionsPerAdvance)
            {
                firstPass = false;
                FurnaceRecipeContentDefinition recipe = slots[0] != null &&
                    FurnaceCatalog.TryGetRecipe(slots[0].Item, out FurnaceRecipeContentDefinition resolvedRecipe)
                    ? resolvedRecipe : null;
                bool canOutput = recipe != null && (slots[2] == null || (slots[2].Item == (Items)recipe.resultItemId &&
                    slots[2].Count + recipe.resultCount <= ResolveMaxStack((Items)recipe.resultItemId)));

                if (recipe == null || !canOutput)
                {
                    if (state.cookProgressMs != 0d || state.cookTotalMs != 0d || !string.IsNullOrEmpty(state.activeRecipeKey))
                    {
                        state.cookProgressMs = state.cookTotalMs = 0d;
                        state.activeRecipeKey = string.Empty;
                        changed = true;
                    }
                    if (state.burnRemainingMs <= 0d || elapsed <= 0d) break;
                    double burnStep = Math.Min(elapsed, state.burnRemainingMs);
                    state.burnRemainingMs -= burnStep;
                    elapsed -= burnStep;
                    changed = true;
                    continue;
                }

                if (state.activeRecipeKey != recipe.key)
                {
                    state.cookProgressMs = 0d;
                    state.activeRecipeKey = recipe.key;
                    changed = true;
                }
                if (state.cookTotalMs != recipe.cookTimeMs)
                {
                    state.cookTotalMs = recipe.cookTimeMs;
                    changed = true;
                }

                if (state.burnRemainingMs <= 0d)
                {
                    if (slots[1] == null || !FurnaceCatalog.TryGetFuel(slots[1].Item, out FurnaceFuelContentDefinition fuel)) break;
                    slots[1].Count--;
                    if (slots[1].Count <= 0) slots[1] = null;
                    state.burnRemainingMs = state.burnTotalMs = fuel.burnTimeMs;
                    changed = true; slotsChanged = true;
                }

                double remainingCook = Math.Max(0d, state.cookTotalMs - state.cookProgressMs);
                double step = Math.Min(elapsed, Math.Min(state.burnRemainingMs, remainingCook));
                if (step > 0d)
                {
                    state.burnRemainingMs -= step;
                    state.cookProgressMs += step;
                    elapsed -= step;
                    changed = true;
                }
                if (state.cookProgressMs < state.cookTotalMs) break;

                // Capacity was checked before any input is consumed. Repeat it at
                // completion as a defensive guard against malformed local state.
                if (slots[0] == null || !FurnaceCatalog.TryGetRecipe(slots[0].Item, out resolvedRecipe) ||
                    (slots[2] != null && (slots[2].Item != (Items)resolvedRecipe.resultItemId ||
                        slots[2].Count + resolvedRecipe.resultCount > ResolveMaxStack((Items)resolvedRecipe.resultItemId))))
                {
                    state.cookProgressMs = 0d;
                    changed = true;
                    break;
                }
                slots[0].Count--;
                if (slots[0].Count <= 0) slots[0] = null;
                if (slots[2] == null) slots[2] = new InventoryItem { Item = (Items)resolvedRecipe.resultItemId, Count = resolvedRecipe.resultCount };
                else slots[2].Count += resolvedRecipe.resultCount;
                state.cookProgressMs = 0d;
                completions++;
                changed = true; slotsChanged = true;
            }
            if (!changed)
            {
                UpdateFurnaceActivity(new ContainerAddress(ContainerKind.Furnace, furnaceId));
                continue;
            }
            container.ReplaceLocal(slots);
            FurnaceStateChanged?.Invoke(new FurnaceStateEvent(furnaceId, container.Revision, state.burnRemainingMs, state.burnTotalMs,
                state.cookProgressMs, state.cookTotalMs));
            persistentChange = true;
            criticalChange |= slotsChanged;
            UpdateFurnaceActivity(new ContainerAddress(ContainerKind.Furnace, furnaceId));
        }
        if (criticalChange) { furnaceProgressDirty = false; SavePersistentContainers(); lastFurnaceProgressSaveAt = now; }
        else if (persistentChange)
        {
            furnaceProgressDirty = true;
            if (now - lastFurnaceProgressSaveAt >= FurnaceProgressSaveIntervalMs)
            {
                furnaceProgressDirty = false;
                SavePersistentContainers();
                lastFurnaceProgressSaveAt = now;
            }
        }
    }

    /// <summary>Lifecycle boundary: persist elapsed progress once before the
    /// offline world is paused, unloaded, or destroyed.</summary>
    public void FlushFurnacePersistence()
    {
        AdvanceFurnaces();
        if (!furnaceProgressDirty) return;
        furnaceProgressDirty = false;
        lastFurnaceProgressSaveAt = realtimeSeconds() * 1000d;
        SavePersistentContainers();
    }

    private void SpillAndRemoveContainer(Vector3Int position, ContainerKind kind)
    {
        var blockPosition = new BlockPosition(position.x, position.y, position.z);
        uint id = FindBlockContainerId(blockPosition);
        var address = new ContainerAddress(kind, id);
        if (!Containers.TryGet(address, out ItemContainerModel container)) return;
        SpillContainer(container, (Vector3)position + Vector3.one * .5f);
        Containers.Close(address);
        openBlockContainers.Remove(id);
        blockContainerPositions.Remove(id);
        furnaces.Remove(id);
        activeFurnaces.Remove(id);
        SavePersistentContainers();
    }

    private void SpillContainer(ItemContainerModel container, Vector3 origin)
    {
        for (int slot = 0; slot < container.SlotCount; slot++)
        {
            InventoryItem item = container.GetItem(slot);
            if (item == null || item.Item == Items.Empty || item.Count <= 0) continue;
            world.GenerateBlock(item, origin + new Vector3((slot % 3 - 1) * .15f, .5f, (slot / 3 % 3 - 1) * .15f), true, "", true, false);
        }
        container.ClearLocal();
    }

    private void SpillSlot(ItemContainerModel container, int slot, Vector3 origin, float chance)
    {
        InventoryItem item = container.GetItem(slot);
        if (item == null || item.Item == Items.Empty || item.Count <= 0 || UnityEngine.Random.value >= chance) return;
        world.GenerateBlock(item, origin + new Vector3((slot % 3 - 1) * .15f, .5f, (slot / 3 % 3 - 1) * .15f), true, "", true, false);
        container.TryConsume(slot, item.Count);
    }

    private void LoadPersistentContainers()
    {
        if (!services.SessionStore.HasKey(ContainerSaveKey)) return;
        try
        {
            ContainerSaveData save = JsonUtility.FromJson<ContainerSaveData>(services.SessionStore.GetString(ContainerSaveKey));
            bool migrated = false;
            foreach (ContainerSaveRecord record in save?.containers ?? Array.Empty<ContainerSaveRecord>())
            {
                ContainerKind kind = (ContainerKind)record.kind;
                if ((kind != ContainerKind.Chest && kind != ContainerKind.Furnace) || record.slots == null) continue;
                foreach (InventoryItem item in record.slots)
                {
                    if (item == null) continue;
                    if ((int)item.Item == 1806) item.Item = Items.Dynamite;
                    else if ((int)item.Item == 1900) item.Item = Items.NetheriteScrap;
                }
                IContainerRules rules = kind == ContainerKind.Furnace
                    ? new FurnaceContainerRules(item => FurnaceCatalog.TryGetRecipe(item.Item, out _), item => FurnaceCatalog.TryGetFuel(item.Item, out _))
                    : UnrestrictedContainerRules.Instance;
                int slotCount = kind == ContainerKind.Furnace ? 3 : 18;
                ItemContainerModel container = Containers.Open(new ContainerAddress(kind, record.id), slotCount, false, rules);
                var resizedSlots = new InventoryItem[slotCount];
                Array.Copy(record.slots, resizedSlots, Math.Min(record.slots.Length, resizedSlots.Length));
                container.ReplaceLocal(resizedSlots);
                for (int slot = slotCount; slot < record.slots.Length; slot++)
                {
                    InventoryItem overflow = record.slots[slot];
                    if (global::Inventory.IsEmptyBlock(overflow) || container.TryAdd(overflow, ResolveMaxStack)) continue;
                    Vector3 dropOrigin = record.hasPosition
                        ? new Vector3(record.x, record.y, record.z)
                        : world.Player != null ? world.Player.position : Vector3.zero;
                    world.GenerateBlock(overflow, dropOrigin + Vector3.up * .5f, true, "", true, false);
                }
                migrated |= record.slots.Length != slotCount;
                if (kind == ContainerKind.Furnace)
                {
                    FurnaceSaveState restoredFurnace = record.furnace ?? new FurnaceSaveState();
                    // Time.realtimeSinceStartup is process-local. Rebase it on
                    // load so an offline world pauses while the application is
                    // closed instead of interpreting that wall time as smelting.
                    restoredFurnace.lastUpdatedAtMs = realtimeSeconds() * 1000d;
                    furnaces[record.id] = restoredFurnace;
                    UpdateFurnaceActivity(container.Address);
                }
                if (record.hasPosition)
                    blockContainerPositions[record.id] = new BlockPosition(record.x, record.y, record.z);
            }
            if (migrated) SavePersistentContainers();
        }
        catch (Exception exception) { Debug.LogWarning("Offline container save was ignored: " + exception.Message); }
    }

    private void SavePersistentContainers()
    {
        var records = new List<ContainerSaveRecord>();
        foreach (ItemContainerModel container in Containers.All)
        {
            if (container.Kind != ContainerKind.Chest && container.Kind != ContainerKind.Furnace) continue;
            var slots = new InventoryItem[container.SlotCount];
            for (int slot = 0; slot < slots.Length; slot++) slots[slot] = container.GetItem(slot);
            var record = new ContainerSaveRecord { kind = (byte)container.Kind, id = container.Address.Id, slots = slots };
            if (container.Kind == ContainerKind.Furnace && furnaces.TryGetValue(container.Address.Id, out FurnaceSaveState furnace))
                record.furnace = furnace;
            if (blockContainerPositions.TryGetValue(container.Address.Id, out BlockPosition position))
            {
                record.hasPosition = true; record.x = position.X; record.y = position.Y; record.z = position.Z;
            }
            records.Add(record);
        }
        services.SessionStore.SetString(ContainerSaveKey, JsonUtility.ToJson(new ContainerSaveData { containers = records.ToArray() }));
        services.SessionStore.Save();
    }

    private static uint BlockContainerId(BlockPosition position) => unchecked((uint)(
        (position.X * 73856093) ^ (position.Y * 19349663) ^ (position.Z * 83492791)));

    private uint ResolveBlockContainerId(BlockPosition position)
    {
        foreach (KeyValuePair<uint, BlockPosition> entry in blockContainerPositions)
            if (entry.Value.Equals(position)) return entry.Key;
        uint id = BlockContainerId(position);
        while (blockContainerPositions.TryGetValue(id, out BlockPosition occupied) && !occupied.Equals(position)) id++;
        blockContainerPositions[id] = position;
        return id;
    }

    private uint FindBlockContainerId(BlockPosition position)
    {
        foreach (KeyValuePair<uint, BlockPosition> entry in blockContainerPositions)
            if (entry.Value.Equals(position)) return entry.Key;
        return BlockContainerId(position);
    }

    private void UpdateFurnaceActivity(ContainerAddress address)
    {
        if (address.Kind != ContainerKind.Furnace) return;
        if (!furnaces.TryGetValue(address.Id, out FurnaceSaveState state) ||
            !Containers.TryGet(address, out ItemContainerModel container))
        {
            activeFurnaces.Remove(address.Id);
            return;
        }
        if (state.burnRemainingMs > 0d || CanStartSmelting(container)) activeFurnaces.Add(address.Id);
        else activeFurnaces.Remove(address.Id);
    }

    private static bool CanStartSmelting(ItemContainerModel container)
    {
        InventoryItem input = container.GetItem(0);
        InventoryItem fuel = container.GetItem(1);
        InventoryItem output = container.GetItem(2);
        if (input == null || fuel == null || !FurnaceCatalog.TryGetRecipe(input.Item, out FurnaceRecipeContentDefinition recipe) ||
            !FurnaceCatalog.TryGetFuel(fuel.Item, out _)) return false;
        return output == null || (output.Item == (Items)recipe.resultItemId &&
            output.Count + recipe.resultCount <= ResolveMaxStack((Items)recipe.resultItemId));
    }
    private static int ResolveMaxStack(Items item) => ItemRegistry.Types.TryGetValue(item, out ItemType type)
        ? Mathf.Max(1, type.MaxStackSize) : StackTypes.Default;

    public LocalLifeSnapshot LocalLife => new LocalLifeSnapshot(health, alive, respawnAtUnixMilliseconds);

    public void SetLocalHealth(int value)
    {
        if (!alive) return;
        health = HealthRules.ClampHealth(value, 20, 0);
        SaveLife();
        EntityHealthChanged?.Invoke(new EntityHealthEvent(LocalEntityId, (ushort)health));
    }

    private bool ValidateContainerMove(ContainerMoveCommand command)
    {
        ContainerKind sourceKind = command.Source.Container.Kind;
        ContainerKind destinationKind = command.Destination.Container.Kind;
        bool sourceEquipment = sourceKind == ContainerKind.PlayerEquipment;
        bool destinationEquipment = destinationKind == ContainerKind.PlayerEquipment;
        if (sourceEquipment || destinationEquipment)
        {
            if (sourceKind != ContainerKind.PlayerInventory && destinationKind != ContainerKind.PlayerInventory)
                return false;
            if (command.Operation != ContainerMoveOperation.Move || command.Count != 0)
                return false;
        }
        return ValidateOpenBlockContainer(command.Source.Container) && ValidateOpenBlockContainer(command.Destination.Container);
    }

    private bool ValidateOpenBlockContainer(ContainerAddress address)
    {
        if (address.Kind != ContainerKind.Chest && address.Kind != ContainerKind.Furnace) return true;
        if (!openBlockContainers.TryGetValue(address.Id, out BlockPosition position)) return false;
        Transform player = world.Player;
        Items expected = address.Kind == ContainerKind.Furnace ? Items.Furnace : Items.Chest;
        return player != null && BlockInteractionRules.IsWithinReach(player.position.x, player.position.y,
                   player.position.z, position, ContainerReach) &&
               VoxelUtils.GetBlockID(world.GetVoxel(position.ToVector3Int())) == (byte)expected;
    }

    private static bool CanInsertEquipment(int slot, InventoryItem item)
    {
        if (item == null || item.Item == Items.Empty) return true;
        if (slot < 0 || slot > 3 || !ItemRegistry.Types.TryGetValue(item.Item, out ItemType type) ||
            !type.Attributes.TryGetValue(AttributeKeys.ArmorCategory, out object category)) return false;
        ArmorCategory expected = (ArmorCategory)(slot + 1);
        return category is ArmorCategory actual && actual == expected;
    }

    private void LoadLife()
    {
        if (!services.SessionStore.HasKey(LifeSaveKey)) return;
        try
        {
            LifeSaveData data = JsonUtility.FromJson<LifeSaveData>(services.SessionStore.GetString(LifeSaveKey));
            if (data == null) return;
            health = HealthRules.ClampHealth(data.health, 20, 0);
            saturation = Mathf.Clamp(data.saturation, 0f, MaximumSaturation);
            alive = data.alive;
            long.TryParse(data.respawnAt, out respawnAtUnixMilliseconds);
            if (!alive && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= respawnAtUnixMilliseconds)
            { alive = true; health = 20; saturation = MaximumSaturation; respawnAtUnixMilliseconds = 0; SaveLife(); }
        }
        catch (Exception exception) { Debug.LogWarning("Offline life save was ignored: " + exception.Message); }
    }

    private void SaveLife()
    {
        services.SessionStore.SetString(LifeSaveKey, JsonUtility.ToJson(new LifeSaveData
        { health = health, saturation = saturation, alive = alive, respawnAt = respawnAtUnixMilliseconds.ToString() }));
        services.SessionStore.Save();
    }

    private int Count(Items item)
    {
        int count = 0;
        for (int slot = 0; slot < playerInventory.SlotCount; slot++)
        {
            InventoryItem value = playerInventory.GetItem(slot);
            if (value != null && value.Item == item) count += value.Count;
        }
        return count;
    }

    private void Consume(Items item, int count)
    {
        for (int slot = 0; slot < playerInventory.SlotCount && count > 0; slot++)
        {
            InventoryItem value = playerInventory.GetItem(slot);
            if (value == null || value.Item != item) continue;
            int consumed = Mathf.Min(count, value.Count);
            playerInventory.TryConsume(slot, consumed);
            count -= consumed;
        }
    }
}

internal static class OfflineExplosionRayMarcher
{
    public static HashSet<Vector3Int> Calculate(World world, Vector3 center, float power,
        float resistanceCap = float.PositiveInfinity)
    {
        var destroyed = new HashSet<Vector3Int>();
        var sampled = new Dictionary<Vector3Int, float>();
        for (int ix = 0; ix < 16; ix++)
        for (int iy = 0; iy < 16; iy++)
        for (int iz = 0; iz < 16; iz++)
        {
            if (ix != 0 && ix != 15 && iy != 0 && iy != 15 && iz != 0 && iz != 15) continue;
            Vector3 direction = new Vector3(ix / 15f * 2f - 1f, iy / 15f * 2f - 1f,
                iz / 15f * 2f - 1f).normalized;
            int hash;
            unchecked
            {
                hash = (Mathf.FloorToInt(center.x) * 73856093) ^ (Mathf.FloorToInt(center.y) * 19349663) ^
                    (Mathf.FloorToInt(center.z) * 83492791) ^ (ix * 374761393) ^
                    (iy * 668265263) ^ (iz * 2147483647);
                hash ^= (int)((uint)hash >> 13);
                hash *= 1274126177;
                hash ^= (int)((uint)hash >> 16);
            }
            float energy = power * (.7f + ((uint)hash / 4294967296f) * .6f);
            Vector3 point = center;
            for (int step = 0; energy > 0 && step < 96; step++)
            {
                Vector3Int cell = Vector3Int.FloorToInt(point);
                if (!sampled.TryGetValue(cell, out float resistance))
                {
                    resistance = -1f;
                    if (!world.IsVoxelInWorld(cell) || world.GetChunkFromVector3(cell) == null)
                        resistance = float.PositiveInfinity;
                    else
                    {
                        byte id = VoxelUtils.GetBlockID(world.GetVoxel(cell));
                        if (id == (byte)Items.Bedrock) resistance = float.PositiveInfinity;
                        else if (id > (byte)Items.Bedrock)
                            resistance = BlockRegistry.Types.TryGetValue((Items)id, out BlockType block)
                                ? block.BlastResistance : 3f;
                    }
                    sampled.Add(cell, resistance);
                }
                if (float.IsPositiveInfinity(resistance)) break;
                if (resistance >= 0f)
                {
                    energy -= (Mathf.Min(resistance, resistanceCap) + .3f) * .3f;
                    if (energy > 0) destroyed.Add(cell);
                }
                point += direction * .3f;
                energy -= .225f;
            }
        }
        return destroyed;
    }
}

public sealed class OfflineFurnaceTickDriver : MonoBehaviour
{
    private OfflineGameSession session;
    private float nextTick;
    public void Initialize(OfflineGameSession value) => session = value;
    private void Update()
    {
        if (session == null || Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + .25f;
        session.AdvanceFurnaces();
    }
    private void OnApplicationPause(bool paused)
    {
        if (paused) session?.FlushFurnacePersistence();
    }
    private void OnApplicationQuit() => session?.FlushFurnacePersistence();
    private void OnDestroy() => session?.FlushFurnacePersistence();
}
