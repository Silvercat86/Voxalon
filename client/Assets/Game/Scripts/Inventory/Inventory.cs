using System;
using System.Collections.Generic;
using System.Linq;
using LZStringCSharp;
using UnityEngine;

/// <summary>Facade over container models; it owns selection and local persistence, never slot state.</summary>
public sealed class Inventory : MonoBehaviour, IItemSelection
{
    private const string SaveKey = "Inventory.ContainerV2";
    private const string SaveTag = "AAvI2:";
    private static readonly ContainerAddress EquipmentAddress = new ContainerAddress(ContainerKind.PlayerEquipment, 0);

    [Serializable] private sealed class SaveData
    {
        public InventoryItem[] player;
        public InventoryItem[] equipment;
        public int coins;
    }

    public event Action<InventoryItem> SelectedItemChanged;
    public event Action<Items> MiningItemChanged;
    public event Action ItemAdded;
    public event Action ContentsChanged;
    public event Action<int> ArmorChanged;
    private IInventoryActions actions;
    private IInventorySession sessionInventory;
    private ItemContainerModel playerContainer;
    private ItemContainerModel equipmentContainer;
    private int selectedIndex;
    private int coins;
    private int creativePage;
    private bool initialized;
    private bool localSavePending;
    private bool hasNotifiedMiningItem;
    private Items lastNotifiedMiningItem;
    private ItemComponents lastNotifiedMiningComponents;

    public Items SelectedItem => GetSelectedBlock();
    public ItemComponents SelectedComponents => GetSelectedInventoryBlock().Components;
    public int currentarmor { get; private set; }
    public int extraHealthFromArmor { get; private set; }
    public bool IsServerAuthoritative => sessionInventory != null && sessionInventory.IsServerAuthoritative;

    public void Initialize(IInventoryActions inventoryActions)
    {
        if (initialized) return;
        actions = inventoryActions ?? throw new ArgumentNullException(nameof(inventoryActions));
        sessionInventory = actions.Inventory ?? throw new InvalidOperationException("Inventory session is missing");
        if (!actions.Containers.TryGet(ContainerAddress.PlayerInventory, out playerContainer))
            throw new InvalidOperationException("Player inventory container is missing");
        actions.Containers.TryGet(EquipmentAddress, out equipmentContainer);
        playerContainer.SlotChanged += OnPlayerSlotChanged;
        playerContainer.SnapshotApplied += OnPlayerSnapshot;
        sessionInventory.SelectedSlotChanged += OnSessionSelectedSlotChanged;
        if (equipmentContainer != null)
        {
            equipmentContainer.SlotChanged += OnEquipmentChanged;
            equipmentContainer.SnapshotApplied += OnEquipmentSnapshot;
        }
        selectedIndex = Mathf.Clamp(sessionInventory.SelectedSlot, 0, PlayerInventoryLayout.HotbarSlotCount - 1);
        RecalculateEquipment();
        initialized = true;
        NotifySelectedItemChanged();
    }

    public void SelectSlot(int index)
    {
        if (!initialized) return;
        index = (index % PlayerInventoryLayout.HotbarSlotCount + PlayerInventoryLayout.HotbarSlotCount) % PlayerInventoryLayout.HotbarSlotCount;
        if (selectedIndex == index) return;
        sessionInventory.SelectSlot(index);
        if (selectedIndex != index)
        {
            selectedIndex = index;
            NotifySelectedItemChanged();
        }
    }

    public int GetSelectedIndex() => selectedIndex;
    public Items GetSelectedBlock() => GetSelectedInventoryBlock().Item;
    public InventoryItem GetSelectedInventoryBlock() => GetSessionSlot(selectedIndex) ?? EmptyItem();
    public InventoryItem GetSessionSlot(int slot) => playerContainer != null && slot >= 0 && slot < playerContainer.SlotCount
        ? playerContainer.GetItem(slot) : null;

    public void Add(Items item, Dictionary<string, object> attributes = null) => AddMultiple(item, 1, attributes);
    public void AddMultiple(Items item, int count, Dictionary<string, object> attributes = null)
    {
        if (!CanMutateLocally() || item == Items.Empty || count <= 0) return;
        var value = new InventoryItem { Item = item, Count = count,
            Attributes = attributes == null ? new Dictionary<string, object>() : new Dictionary<string, object>(attributes) };
        if (!playerContainer.TryAdd(value, ResolveMaxStack)) return;
        ItemAdded?.Invoke();
        SaveInventory();
    }

    public void Remove(Items item)
    {
        if (!CanMutateLocally()) return;
        for (int slot = 0; slot < playerContainer.SlotCount; slot++)
        {
            if (playerContainer.GetSlot(slot).ItemId != (ushort)item) continue;
            playerContainer.TryConsume(slot); SaveInventory(); return;
        }
    }

    public void RemoveFromActiveSlot(bool removeAll = false)
    {
        if (!CanMutateLocally()) return;
        InventorySlotState state = playerContainer.GetSlot(selectedIndex);
        if (state.ItemId == 0) return;
        playerContainer.TryConsume(selectedIndex, removeAll ? state.Count : 1); SaveInventory();
    }

    public SessionActionResult DropSelectedItem(Vector3 origin, Vector3 direction, bool dropAll)
    {
        if (!initialized) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        return actions.DropSelectedItem(new DropSelectedItemCommand(
            new Float3(origin.x, origin.y, origin.z), new Float3(direction.x, direction.y, direction.z), dropAll));
    }

    public bool ConsumeSelectedItem(Items expectedItem, int count = 1)
    {
        if (!CanMutateLocally() || count <= 0) return false;
        InventorySlotState state = playerContainer.GetSlot(selectedIndex);
        if (state.ItemId != (ushort)expectedItem || state.Count < count) return false;
        if (!playerContainer.TryConsume(selectedIndex, count)) return false;
        SaveInventory();
        return true;
    }

    public int CountBlockInInventory(InventoryItem required) => required == null ? 0 : Count(required.Item);
    public bool HasSingleBlock(InventoryItem required) => required != null && Count(required.Item) >= required.Count;
    public bool HasBlocks(List<InventoryItem> required) => required != null && required.All(HasSingleBlock);

    public bool CanFitItem(Items item, int count)
    {
        if (playerContainer == null || item == Items.Empty || count <= 0) return false;
        int max = ResolveMaxStack(item), capacity = 0;
        for (int slot = 0; slot < playerContainer.SlotCount; slot++)
        {
            InventoryItem value = playerContainer.GetItem(slot);
            if (IsEmptyBlock(value)) capacity += max;
            else if (value.Item == item) capacity += Mathf.Max(0, max - value.Count);
        }
        return capacity >= count;
    }

    public void ClearInventory()
    {
        if (!CanMutateLocally()) return;
        playerContainer.ClearLocal(); equipmentContainer?.ClearLocal(); SaveInventory();
    }
    public void EmptyInventory() => ClearInventory();
    public void DropAllBlocks() => ClearInventory();
    public int GetThornsLevel() => SumEquipmentAttribute(AttributeKeys.RuneTypes.ThornsRune);
    public void checkarmor() => RecalculateEquipment();

    public void FillNextCreativeHotbarPage(int direction)
    {
        if (!CanMutateLocally()) return;
        Items[] values = BlockRegistry.Types.Keys.Concat(ItemRegistry.Types.Keys).Distinct().ToArray();
        int pages = Mathf.Max(1, Mathf.CeilToInt(values.Length / (float)PlayerInventoryLayout.HotbarSlotCount));
        creativePage = (creativePage + direction + pages) % pages;
        InventoryItem[] snapshot = Snapshot(playerContainer);
        for (int slot = 0; slot < PlayerInventoryLayout.HotbarSlotCount; slot++) snapshot[slot] = null;
        int start = creativePage * PlayerInventoryLayout.HotbarSlotCount;
        for (int slot = 0; slot < PlayerInventoryLayout.HotbarSlotCount && start + slot < values.Length; slot++)
            snapshot[slot] = new InventoryItem { Item = values[start + slot], Count = ResolveMaxStack(values[start + slot]),
                Attributes = new Dictionary<string, object>() };
        playerContainer.ReplaceLocal(snapshot); SelectSlot(0);
    }

    public bool PickCreativeBlock(Items block)
    {
        if (!CanMutateLocally() || DebugMenu.Instance == null || !DebugMenu.Instance.IsCreativeModeActive ||
            !BlockRegistry.Types.ContainsKey(block)) return false;

        for (int slot = 0; slot < PlayerInventoryLayout.HotbarSlotCount; slot++)
        {
            InventoryItem existing = GetSessionSlot(slot);
            if (IsEmptyBlock(existing) || existing.Item != block) continue;
            SelectSlot(slot);
            return true;
        }

        InventoryItem[] snapshot = Snapshot(playerContainer);
        snapshot[selectedIndex] = new InventoryItem
        {
            Item = block,
            Count = ResolveMaxStack(block),
            Attributes = new Dictionary<string, object>()
        };
        if (!playerContainer.ReplaceLocal(snapshot)) return false;
        SaveInventory();
        return true;
    }

    public void SetCoins(int value) { coins = Mathf.Max(0, value); SaveInventory(); }
    public int GetCoins() => coins;
    public void AddCoins(int amount) { coins = Mathf.Max(0, coins + amount); SaveInventory(); }
    public void RemoveCoins(int amount) { coins = Mathf.Max(0, coins - amount); SaveInventory(); }
    public void UpdateCoinsUI() { }
    public void OnInventoryOpen() { }
    public void OnInventoryClose() { }
    public void UpdateInventory(bool emptyInventory = false, bool shouldRefresh = false) => NotifySelectedItemChanged();
    public void ConfigurePlayerTransform(Transform value) { }
    public void GetItemTexture(Items item, out Texture texture) => texture = ItemIconResolver.Resolve(item);

    public void SaveInventory()
    {
        if (!CanMutateLocally()) return;
        var data = new SaveData { player = Snapshot(playerContainer), equipment = Snapshot(equipmentContainer), coins = coins };
        string json = JsonUtility.ToJson(data);
        string base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        ClientCloudPlayerPrefs.SetString(LocalGameSaveKeys.For(SaveKey), SaveTag + LZString.CompressToBase64(base64)); ClientCloudPlayerPrefs.Save();
    }

    private void LateUpdate()
    {
        if (!localSavePending) return;
        localSavePending = false;
        SaveInventory();
    }

    public void LoadInventory()
    {
        if (!CanMutateLocally() || !ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(SaveKey))) return;
        try
        {
            string packed = ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(SaveKey));
            if (!packed.StartsWith(SaveTag, StringComparison.Ordinal)) return;
            string base64 = LZString.DecompressFromBase64(packed.Substring(SaveTag.Length));
            SaveData data = JsonUtility.FromJson<SaveData>(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
            bool migratedPlayer = data?.player != null && data.player.Length != playerContainer.SlotCount;
            if (data?.player != null)
                foreach (InventoryItem item in data.player)
                {
                    if (item == null) continue;
                    if ((int)item.Item == 1806) item.Item = Items.Dynamite;
                    else if ((int)item.Item == 1900) item.Item = Items.NetheriteScrap;
                }
            if (data?.player != null)
            {
                var resizedPlayer = new InventoryItem[playerContainer.SlotCount];
                Array.Copy(data.player, resizedPlayer, Math.Min(data.player.Length, resizedPlayer.Length));
                playerContainer.ReplaceLocal(resizedPlayer);
                for (int slot = resizedPlayer.Length; slot < data.player.Length; slot++)
                {
                    InventoryItem overflow = data.player[slot];
                    if (IsEmptyBlock(overflow) || playerContainer.TryAdd(overflow, ResolveMaxStack)) continue;
                    if (actions is ILegacyInventoryOverflowSink sink && sink.TryDropLegacyInventoryOverflow(overflow)) continue;
                    Debug.LogError($"Could not preserve legacy inventory item from removed slot {slot}.");
                }
            }
            if (equipmentContainer != null && data?.equipment?.Length == equipmentContainer.SlotCount) equipmentContainer.ReplaceLocal(data.equipment);
            coins = Mathf.Max(0, data?.coins ?? 0);
            if (migratedPlayer) SaveInventory();
        }
        catch (Exception exception) { Debug.LogWarning("Inventory save was ignored: " + exception.Message); }
    }

    private int Count(Items item)
    {
        int result = 0;
        if (playerContainer == null) return result;
        for (int slot = 0; slot < playerContainer.SlotCount; slot++)
        { InventoryItem value = playerContainer.GetItem(slot); if (!IsEmptyBlock(value) && value.Item == item) result += value.Count; }
        return result;
    }

    private void RecalculateEquipment()
    {
        currentarmor = 0; extraHealthFromArmor = 0;
        if (equipmentContainer != null)
        {
            for (int slot = 0; slot < equipmentContainer.SlotCount; slot++)
            {
                InventoryItem value = equipmentContainer.GetItem(slot);
                if (IsEmptyBlock(value)) continue;
                if (ItemRegistry.Types.TryGetValue(value.Item, out ItemType type) && type.Attributes.TryGetValue(AttributeKeys.Armor, out object armor)) currentarmor += Convert.ToInt32(armor);
                currentarmor += Attribute(value, AttributeKeys.RuneTypes.ProtectionRune);
                extraHealthFromArmor += Attribute(value, AttributeKeys.RuneTypes.HealthRune) * 2;
            }
        }
        ArmorChanged?.Invoke(currentarmor);
    }

    private int SumEquipmentAttribute(string key)
    {
        int result = 0;
        if (equipmentContainer == null) return result;
        for (int slot = 0; slot < equipmentContainer.SlotCount; slot++) result += Attribute(equipmentContainer.GetItem(slot), key);
        return result;
    }
    private static int Attribute(InventoryItem item, string key)
    {
        if (item?.Attributes == null || !item.Attributes.TryGetValue(key, out object value)) return 0;
        try { return Convert.ToInt32(value); } catch { return 0; }
    }
    private bool CanMutateLocally() => initialized && !sessionInventory.IsServerAuthoritative;
    private static int ResolveMaxStack(Items item) => ItemRegistry.Types.TryGetValue(item, out ItemType type) ? Mathf.Max(1, type.MaxStackSize) : StackTypes.Default;
    private static InventoryItem[] Snapshot(ItemContainerModel container)
    {
        if (container == null) return Array.Empty<InventoryItem>();
        var values = new InventoryItem[container.SlotCount];
        for (int slot = 0; slot < values.Length; slot++) values[slot] = container.GetItem(slot);
        return values;
    }
    private static InventoryItem EmptyItem() => new InventoryItem { Item = Items.Empty, Count = 0, Attributes = new Dictionary<string, object>() };
    public static bool IsEmptyBlock(InventoryItem item) => item == null || item.Item == Items.Empty || item.Count <= 0;
    private void OnPlayerSlotChanged(ItemContainerModel container, int slot)
    {
        if (initialized && !sessionInventory.IsServerAuthoritative) localSavePending = true;
        ContentsChanged?.Invoke();
        if (slot == selectedIndex) NotifySelectedItemChanged();
    }
    private void OnSessionSelectedSlotChanged(int slot)
    {
        int clamped = Mathf.Clamp(slot, 0, PlayerInventoryLayout.HotbarSlotCount - 1);
        if (selectedIndex == clamped) return;
        selectedIndex = clamped;
        NotifySelectedItemChanged();
    }
    private void OnPlayerSnapshot(ItemContainerModel container)
    {
        ContentsChanged?.Invoke();
        NotifySelectedItemChanged();
    }
    private void OnEquipmentChanged(ItemContainerModel container, int slot)
    {
        if (initialized && !sessionInventory.IsServerAuthoritative) localSavePending = true;
        RecalculateEquipment();
    }
    private void OnEquipmentSnapshot(ItemContainerModel container) => RecalculateEquipment();
    private void NotifySelectedItemChanged()
    {
        InventoryItem selected = GetSelectedInventoryBlock();
        SelectedItemChanged?.Invoke(selected);
        if (hasNotifiedMiningItem && lastNotifiedMiningItem == selected.Item &&
            (lastNotifiedMiningComponents == null ? selected.Components == null :
                lastNotifiedMiningComponents.ContentEquals(selected.Components))) return;
        hasNotifiedMiningItem = true;
        lastNotifiedMiningItem = selected.Item;
        lastNotifiedMiningComponents = selected.Components?.DeepClone();
        MiningItemChanged?.Invoke(selected.Item);
    }

    private void OnDestroy()
    {
        if (localSavePending) { localSavePending = false; SaveInventory(); }
        if (playerContainer != null) { playerContainer.SlotChanged -= OnPlayerSlotChanged; playerContainer.SnapshotApplied -= OnPlayerSnapshot; }
        if (sessionInventory != null) sessionInventory.SelectedSlotChanged -= OnSessionSelectedSlotChanged;
        if (equipmentContainer != null) { equipmentContainer.SlotChanged -= OnEquipmentChanged; equipmentContainer.SnapshotApplied -= OnEquipmentSnapshot; }
    }
}
