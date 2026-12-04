using System;
using System.Collections.Generic;

public enum ContainerKind : byte
{
    PlayerInventory = 1,
    PlayerEquipment = 2,
    Chest = 3,
    Furnace = 4,
    Crafting = 5,
    Temporary = 6
}

public static class PlayerInventoryLayout
{
    public const int HotbarSlotCount = 6;
    public const int MainSlotCount = 18;
    public const int TotalSlotCount = HotbarSlotCount + MainSlotCount;
}

public readonly struct ContainerAddress : IEquatable<ContainerAddress>
{
    public static readonly ContainerAddress PlayerInventory = new ContainerAddress(ContainerKind.PlayerInventory, 0);

    public readonly ContainerKind Kind;
    public readonly uint Id;

    public ContainerAddress(ContainerKind kind, uint id)
    {
        Kind = kind;
        Id = id;
    }

    public bool Equals(ContainerAddress other) => Kind == other.Kind && Id == other.Id;
    public override bool Equals(object obj) => obj is ContainerAddress other && Equals(other);
    public override int GetHashCode() => ((int)Kind * 397) ^ (int)Id;
    public override string ToString() => $"{Kind}:{Id}";
}

public readonly struct ContainerSlotAddress : IEquatable<ContainerSlotAddress>
{
    public readonly ContainerAddress Container;
    public readonly int Slot;

    public ContainerSlotAddress(ContainerAddress container, int slot)
    {
        Container = container;
        Slot = slot;
    }

    public bool Equals(ContainerSlotAddress other) => Container.Equals(other.Container) && Slot == other.Slot;
    public override bool Equals(object obj) => obj is ContainerSlotAddress other && Equals(other);
    public override int GetHashCode() => (Container.GetHashCode() * 397) ^ Slot;
    public override string ToString() => $"{Container}/{Slot}";
}

public readonly struct ContainerMoveCommand
{
    public readonly ContainerSlotAddress Source;
    public readonly ContainerSlotAddress Destination;
    public readonly ushort Count;
    public readonly uint SourceRevision;
    public readonly uint DestinationRevision;
    public readonly ContainerMoveOperation Operation;

    public ContainerMoveCommand(ContainerSlotAddress source, ContainerSlotAddress destination, ushort count = 0,
        uint sourceRevision = uint.MaxValue, uint destinationRevision = uint.MaxValue,
        ContainerMoveOperation operation = ContainerMoveOperation.Move)
    {
        Source = source;
        Destination = destination;
        Count = count;
        SourceRevision = sourceRevision;
        DestinationRevision = destinationRevision;
        Operation = operation;
    }
}

public enum ContainerMoveOperation : byte
{
    Move = 0,
    QuickMove = 1
}

public interface IContainerRules
{
    bool CanInsert(int slot, InventoryItem item);
    bool CanExtract(int slot, InventoryItem item);
}

public sealed class UnrestrictedContainerRules : IContainerRules
{
    public static readonly UnrestrictedContainerRules Instance = new UnrestrictedContainerRules();
    private UnrestrictedContainerRules() { }
    public bool CanInsert(int slot, InventoryItem item) => true;
    public bool CanExtract(int slot, InventoryItem item) => true;
}

public sealed class FurnaceContainerRules : IContainerRules
{
    private readonly Func<InventoryItem, bool> acceptsInput;
    private readonly Func<InventoryItem, bool> acceptsFuel;

    public FurnaceContainerRules(Func<InventoryItem, bool> acceptsInput, Func<InventoryItem, bool> acceptsFuel)
    {
        this.acceptsInput = acceptsInput ?? throw new ArgumentNullException(nameof(acceptsInput));
        this.acceptsFuel = acceptsFuel ?? throw new ArgumentNullException(nameof(acceptsFuel));
    }

    public bool CanInsert(int slot, InventoryItem item)
    {
        if (slot == 0) return acceptsInput(item);
        if (slot == 1) return acceptsFuel(item);
        return false; // Output is produced by the furnace, never inserted by a player.
    }

    public bool CanExtract(int slot, InventoryItem item) => slot >= 0 && slot <= 2;
}

public sealed class SlotContainerRules : IContainerRules
{
    private readonly Func<int, InventoryItem, bool> canInsert;
    private readonly Func<int, InventoryItem, bool> canExtract;

    public SlotContainerRules(Func<int, InventoryItem, bool> insert,
        Func<int, InventoryItem, bool> extract = null)
    {
        canInsert = insert ?? throw new ArgumentNullException(nameof(insert));
        canExtract = extract ?? ((_, __) => true);
    }

    public bool CanInsert(int slot, InventoryItem item) => canInsert(slot, item);
    public bool CanExtract(int slot, InventoryItem item) => canExtract(slot, item);
}

public sealed class ItemContainerModel
{
    private readonly InventoryItem[] slots;

    public event Action<ItemContainerModel, int> SlotChanged;
    public event Action<ItemContainerModel> SnapshotApplied;

    public ContainerAddress Address { get; }
    public ContainerKind Kind => Address.Kind;
    public int SlotCount => slots.Length;
    public uint Revision { get; private set; }
    public bool IsServerAuthoritative { get; }
    public IContainerRules Rules { get; }

    public ItemContainerModel(ContainerAddress address, int slotCount, bool isServerAuthoritative,
        IContainerRules rules = null)
    {
        if (slotCount <= 0) throw new ArgumentOutOfRangeException(nameof(slotCount));
        Address = address;
        slots = new InventoryItem[slotCount];
        IsServerAuthoritative = isServerAuthoritative;
        Rules = rules ?? UnrestrictedContainerRules.Instance;
    }

    public InventorySlotState GetSlot(int slot)
    {
        if (slot < 0 || slot >= slots.Length) throw new ArgumentOutOfRangeException(nameof(slot));
        return ToState(slots[slot]);
    }

    public bool TryGetSlot(int slot, out InventorySlotState state)
    {
        if (slot < 0 || slot >= slots.Length)
        {
            state = default;
            return false;
        }
        state = ToState(slots[slot]);
        return true;
    }

    public InventoryItem GetItem(int slot)
    {
        if (slot < 0 || slot >= slots.Length) throw new ArgumentOutOfRangeException(nameof(slot));
        return Clone(slots[slot]);
    }

    public bool ApplySnapshot(uint revision, IReadOnlyList<InventorySlotState> values)
    {
        if (values == null || values.Count != slots.Length || revision < Revision) return false;
        Revision = revision;
        for (int slot = 0; slot < slots.Length; slot++) slots[slot] = FromState(values[slot]);
        SnapshotApplied?.Invoke(this);
        return true;
    }

    public bool ApplySnapshot(uint revision, IReadOnlyList<InventoryItem> values)
    {
        if (values == null || values.Count != slots.Length || revision < Revision) return false;
        Revision = revision;
        for (int slot = 0; slot < slots.Length; slot++) slots[slot] = Clone(values[slot]);
        SnapshotApplied?.Invoke(this);
        return true;
    }

    // Replace the visible projection without advancing the server revision. Only changed
    // slots notify views, so a confirmed move does not redraw the entire container.
    public bool ApplyPrediction(uint revision, IReadOnlyList<InventoryItem> values)
    {
        if (!IsServerAuthoritative || values == null || values.Count != slots.Length || revision < Revision) return false;
        Revision = revision;
        for (int slot = 0; slot < slots.Length; slot++)
        {
            InventoryItem next = values[slot];
            if (ToState(slots[slot]).ItemId == ToState(next).ItemId &&
                ToState(slots[slot]).Count == ToState(next).Count &&
                ComponentsEqual(slots[slot]?.Components, next?.Components)) continue;
            slots[slot] = Clone(next);
            SlotChanged?.Invoke(this, slot);
        }
        return true;
    }

    public bool ApplySlot(uint revision, int slot, InventorySlotState state)
    {
        return ApplySlot(revision, slot, state, null);
    }

    public bool ApplySlot(uint revision, int slot, InventorySlotState state, ItemComponents components)
    {
        if (slot < 0 || slot >= slots.Length || revision < Revision) return false;
        Revision = revision;
        state = Normalize(state);
        InventorySlotState current = ToState(slots[slot]);
        if (current.ItemId == state.ItemId && current.Count == state.Count && ComponentsEqual(slots[slot]?.Components, components)) return true;
        slots[slot] = FromState(state);
        if (slots[slot] != null) slots[slot].Components = components?.DeepClone();
        SlotChanged?.Invoke(this, slot);
        return true;
    }

    public bool ReplaceLocal(IReadOnlyList<InventoryItem> values)
    {
        if (IsServerAuthoritative || values == null || values.Count != slots.Length) return false;
        for (int slot = 0; slot < slots.Length; slot++) slots[slot] = Clone(values[slot]);
        Revision++;
        SnapshotApplied?.Invoke(this);
        return true;
    }

    public bool TryAdd(InventoryItem item, Func<Items, int> maxStackResolver)
    {
        if (IsServerAuthoritative || IsEmpty(item) || maxStackResolver == null) return false;
        int maxStack = Math.Max(1, maxStackResolver(item.Item));
        int capacity = 0;
        for (int slot = 0; slot < slots.Length; slot++)
        {
            if (IsEmpty(slots[slot])) capacity += maxStack;
            else if (SameStack(slots[slot], item)) capacity += Math.Max(0, maxStack - slots[slot].Count);
        }
        if (capacity < item.Count) return false;

        int remaining = item.Count;
        for (int slot = 0; slot < slots.Length && remaining > 0; slot++)
        {
            if (!SameStack(slots[slot], item) || slots[slot].Count >= maxStack) continue;
            int added = Math.Min(maxStack - slots[slot].Count, remaining);
            slots[slot].Count += added;
            remaining -= added;
            Changed(slot);
        }
        for (int slot = 0; slot < slots.Length && remaining > 0; slot++)
        {
            if (!IsEmpty(slots[slot])) continue;
            int added = Math.Min(maxStack, remaining);
            slots[slot] = Clone(item);
            slots[slot].Count = added;
            remaining -= added;
            Changed(slot);
        }
        return true;
    }

    public bool TryConsume(int slot, int count = 1)
    {
        if (IsServerAuthoritative || slot < 0 || slot >= slots.Length || count <= 0 ||
            IsEmpty(slots[slot]) || slots[slot].Count < count) return false;
        slots[slot].Count -= count;
        if (slots[slot].Count == 0) slots[slot] = null;
        Changed(slot);
        return true;
    }

    public bool TryMoveTo(ItemContainerModel destination, int sourceSlot, int destinationSlot, int count,
        Func<Items, int> maxStackResolver)
    {
        if (destination == null || IsServerAuthoritative || destination.IsServerAuthoritative ||
            sourceSlot < 0 || sourceSlot >= slots.Length || destinationSlot < 0 || destinationSlot >= destination.slots.Length ||
            (ReferenceEquals(this, destination) && sourceSlot == destinationSlot) ||
            IsEmpty(slots[sourceSlot]) || maxStackResolver == null) return false;
        InventoryItem source = slots[sourceSlot];
        InventoryItem target = destination.slots[destinationSlot];
        if (!Rules.CanExtract(sourceSlot, source) || !destination.Rules.CanInsert(destinationSlot, source)) return false;
        if (!IsEmpty(target) && (!destination.Rules.CanExtract(destinationSlot, target) || !Rules.CanInsert(sourceSlot, target)))
            return false;
        int moving = count <= 0 ? source.Count : Math.Min(count, source.Count);

        if (IsEmpty(target))
        {
            destination.slots[destinationSlot] = Clone(source);
            destination.slots[destinationSlot].Count = moving;
            source.Count -= moving;
            if (source.Count == 0) slots[sourceSlot] = null;
        }
        else if (SameStack(source, target))
        {
            int available = Math.Max(0, maxStackResolver(source.Item) - target.Count);
            if (available == 0) return false;
            moving = Math.Min(moving, available);
            target.Count += moving;
            source.Count -= moving;
            if (source.Count == 0) slots[sourceSlot] = null;
        }
        else
        {
            if (count > 0 && count < source.Count) return false;
            slots[sourceSlot] = target;
            destination.slots[destinationSlot] = source;
        }
        Changed(sourceSlot);
        if (!ReferenceEquals(this, destination) || sourceSlot != destinationSlot) destination.Changed(destinationSlot);
        return true;
    }

    public bool ClearLocal()
    {
        if (IsServerAuthoritative) return false;
        for (int slot = 0; slot < slots.Length; slot++)
        {
            if (IsEmpty(slots[slot])) continue;
            slots[slot] = null;
            Changed(slot);
        }
        return true;
    }

    private static InventorySlotState Normalize(InventorySlotState state)
    {
        return state.ItemId == 0 || state.Count == 0 ? default : state;
    }

    private void Changed(int slot)
    {
        Revision++;
        SlotChanged?.Invoke(this, slot);
    }

    private static InventorySlotState ToState(InventoryItem item) => IsEmpty(item) ? default :
        new InventorySlotState((ushort)item.Item, (ushort)Math.Min(ushort.MaxValue, item.Count));

    private static InventoryItem FromState(InventorySlotState state) => state.ItemId == 0 || state.Count == 0 ? null :
        new InventoryItem { Item = (Items)state.ItemId, Count = state.Count, Attributes = new Dictionary<string, object>() };

    private static InventoryItem Clone(InventoryItem item) => IsEmpty(item) ? null : new InventoryItem
    {
        Item = item.Item,
        Count = item.Count,
        Components = item.Components?.DeepClone(),
        Attributes = item.Attributes == null ? new Dictionary<string, object>() : new Dictionary<string, object>(item.Attributes)
    };

    private static bool IsEmpty(InventoryItem item) => item == null || item.Item == Items.Empty || item.Count <= 0;

    private static bool SameStack(InventoryItem a, InventoryItem b)
    {
        if (IsEmpty(a) || IsEmpty(b) || a.Item != b.Item || !ComponentsEqual(a.Components, b.Components)) return false;
        Dictionary<string, object> left = a.Attributes;
        Dictionary<string, object> right = b.Attributes;
        if (left == null || left.Count == 0) return right == null || right.Count == 0;
        if (right == null || left.Count != right.Count) return false;
        foreach (KeyValuePair<string, object> pair in left)
            if (!right.TryGetValue(pair.Key, out object value) || !Equals(pair.Value, value)) return false;
        return true;
    }

    private static bool ComponentsEqual(ItemComponents left, ItemComponents right)
    {
        if (left == null || left.Values.Count == 0) return right == null || right.Values.Count == 0;
        return right != null && left.ContentEquals(right);
    }
}

public sealed class ContainerCollection
{
    private readonly Dictionary<ContainerAddress, ItemContainerModel> containers =
        new Dictionary<ContainerAddress, ItemContainerModel>();

    public event Action<ItemContainerModel> ContainerOpened;
    public event Action<ContainerAddress> ContainerClosed;

    public ItemContainerModel Open(ContainerAddress address, int slotCount, bool isServerAuthoritative,
        IContainerRules rules = null)
    {
        if (containers.TryGetValue(address, out ItemContainerModel existing))
        {
            if (existing.SlotCount != slotCount || existing.IsServerAuthoritative != isServerAuthoritative)
                throw new InvalidOperationException($"Container {address} is already open with a different contract");
            return existing;
        }
        var container = new ItemContainerModel(address, slotCount, isServerAuthoritative, rules);
        containers.Add(address, container);
        ContainerOpened?.Invoke(container);
        return container;
    }

    public bool TryGet(ContainerAddress address, out ItemContainerModel container) =>
        containers.TryGetValue(address, out container);

    public bool Close(ContainerAddress address)
    {
        if (!containers.Remove(address)) return false;
        ContainerClosed?.Invoke(address);
        return true;
    }

    public int Count => containers.Count;
    public IEnumerable<ItemContainerModel> All => containers.Values;
}
