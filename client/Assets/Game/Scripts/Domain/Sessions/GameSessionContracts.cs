using System;
using System.Collections.Generic;

public static class SessionCapabilities
{
    public const string WorldActionsV1 = "world-actions-v1";
    public const string InventoryActionsV1 = "inventory-actions-v1";
    public const string ChunkStreamingV1 = "chunk-streaming-v1";
    public const string CombatV1 = "combat-v1";
    public const string CraftingV1 = "crafting-v1";
    public const string ContainerSessionsV1 = "container-sessions-v1";
    public const string FurnaceV1 = "furnace-v1";
    public const string AuthoritativeHealthV1 = "authoritative-health-v1";
    public const string FoodSaturationV1 = "food-saturation-v1";
    public const string DoorsV1 = "doors-v1";
    public const string DynamiteV1 = "dynamite-v1";
    public const string ServerUiV1 = "server-ui-v1";
    public const string PrimitiveUiV1 = "primitive-ui-v1";
    public const string PrimitiveUiV2 = "primitive-ui-v2";
    public const string PrimitiveUiV3 = "primitive-ui-v3";
    public const string PrimitiveUiV4 = "primitive-ui-v4";
    public const string PrimitiveUiV5 = "primitive-ui-v5";
    public const string PrimitiveUiV6 = "primitive-ui-v6";
    public const string PrimitiveUiV7 = "primitive-ui-v7";
    public const string PrimitiveUiV8 = "primitive-ui-v8";
    public const string PrimitiveHudV1 = "primitive-hud-v1";
    public const string ServerUiPatchV1 = "server-ui-patch-v1";
    public const string EquipmentGlintV1 = "equipment-glint-v1";
    public const string DropMotionV1 = "drop-motion-v1";
    public const string DropChangeBatchV1 = "drop-change-batch-v1";
    public const string OnlineAdsV1 = "online-ads-v1";
    public const string WorldDisplaysV1 = "world-displays-v1";

    public static readonly string[] Client =
    {
        WorldActionsV1,
        InventoryActionsV1,
        ChunkStreamingV1,
        CombatV1,
        CraftingV1,
        FurnaceV1,
        ContainerSessionsV1,
        AuthoritativeHealthV1,
        FoodSaturationV1,
        DoorsV1,
        DynamiteV1,
        ServerUiV1,
        PrimitiveUiV1,
        PrimitiveUiV2,
        PrimitiveUiV3,
        PrimitiveUiV4,
        PrimitiveUiV5,
        PrimitiveUiV6,
        PrimitiveUiV7,
        PrimitiveUiV8,
        PrimitiveHudV1,
        ServerUiPatchV1,
        EquipmentGlintV1,
        DropMotionV1,
        DropChangeBatchV1,
        OnlineAdsV1,
        WorldDisplaysV1
    };
}

/// <summary>Stable names of client-owned UI images that a server may reference.</summary>
public static class ServerUiImageAssets
{
    private static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        "window", "slot", "button", "button_pressed", "selection", "toolbelt", "inventory_panel",
        "gold_coin", "meteor_arrow", "furnace_fire", "furnace_arrow",
        "heart", "heart_empty", "heart_full", "heart_half",
        "armor", "armor_empty", "armor_full", "armor_half",
        "hunger", "hunger_empty", "hunger_full",
        "empty_armor_slot_helmet", "empty_armor_slot_chestplate",
        "empty_armor_slot_leggings", "empty_armor_slot_boots",
        "voxalon_logo", "main_menu_background",
        "mobile_attack", "mobile_place", "mobile_jump", "mobile_joystick"
    };

    public static bool Supports(string asset) => !string.IsNullOrEmpty(asset) && Allowed.Contains(asset);
}

public readonly struct StartBreakingCommand
{
    public readonly BlockPosition Position;

    public StartBreakingCommand(BlockPosition position)
    {
        Position = position;
    }
}

public readonly struct CompleteBreakingCommand
{
    public readonly BlockPosition Position;
    public readonly Items HeldItem;

    public CompleteBreakingCommand(BlockPosition position, Items heldItem)
    {
        Position = position;
        HeldItem = heldItem;
    }
}

public enum SessionActionStatus : byte
{
    Applied,
    Pending,
    Rejected
}

public enum SessionRejectionReason : byte
{
    None,
    Disconnected,
    InvalidPosition,
    InvalidState,
    OutOfRange,
    TooFast,
    InventoryFull,
    Conflict,
    RateLimited,
    Collision,
    Unsupported,
    Unknown
}

public readonly struct SessionActionResult
{
    public readonly SessionActionStatus Status;
    public readonly SessionRejectionReason RejectionReason;
    public bool IsApplied => Status == SessionActionStatus.Applied;
    public bool IsAccepted => Status != SessionActionStatus.Rejected;

    private SessionActionResult(SessionActionStatus status, SessionRejectionReason rejectionReason)
    {
        Status = status;
        RejectionReason = rejectionReason;
    }

    public static SessionActionResult Applied() => new SessionActionResult(SessionActionStatus.Applied, SessionRejectionReason.None);
    public static SessionActionResult Pending() => new SessionActionResult(SessionActionStatus.Pending, SessionRejectionReason.None);
    public static SessionActionResult Rejected(SessionRejectionReason reason) => new SessionActionResult(SessionActionStatus.Rejected, reason);
}

public readonly struct BlockChangedEvent
{
    public readonly BlockPosition Position;
    public readonly ushort Voxel;

    public BlockChangedEvent(BlockPosition position, ushort voxel)
    {
        Position = position;
        Voxel = voxel;
    }
}

public readonly struct EntityStateEvent
{
    public readonly uint EntityId;
    public readonly uint ClientTick;
    public readonly Float3 Position;
    public readonly Float3 Velocity;
    public readonly float Yaw;
    public readonly float Pitch;
    public readonly byte Flags;

    public EntityStateEvent(uint entityId, uint clientTick, Float3 position,
        Float3 velocity, float yaw, float pitch, byte flags)
    {
        EntityId = entityId;
        ClientTick = clientTick;
        Position = position;
        Velocity = velocity;
        Yaw = yaw;
        Pitch = pitch;
        Flags = flags;
    }
}

public readonly struct Float3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public Float3(float x, float y, float z) { X = x; Y = y; Z = z; }
}

public readonly struct SessionActionRejectedEvent
{
    public readonly SessionRejectionReason Reason;
    public readonly string Operation;
    public readonly string Message;
    public readonly BlockPosition? Position;

    public SessionActionRejectedEvent(SessionRejectionReason reason, string operation, string message,
        BlockPosition? position = null)
    {
        Reason = reason;
        Operation = operation;
        Message = message;
        Position = position;
    }
}

public readonly struct PlaceBlockCommand
{
    public readonly BlockPosition Position;
    public readonly ushort Voxel;

    public PlaceBlockCommand(BlockPosition position, ushort voxel)
    {
        Position = position;
        Voxel = voxel;
    }
}

public interface ISessionLifecycle : IDisposable
{
    SessionActionResult Start();
    SessionActionResult Disconnect();
    SessionActionResult Reconnect();
}

public readonly struct AttackEntityCommand
{
    public readonly uint EntityId;

    public AttackEntityCommand(uint entityId) => EntityId = entityId;
}

public interface ICombatActions
{
    SessionActionResult AttackEntity(AttackEntityCommand command);
}

public readonly struct SaturationChangedEvent
{
    public readonly float Current;
    public readonly float Maximum;

    public SaturationChangedEvent(float current, float maximum)
    {
        Current = current;
        Maximum = maximum;
    }
}

public readonly struct StartEatingCommand
{
    public readonly ushort ItemId;
    public StartEatingCommand(ushort itemId) => ItemId = itemId;
}

public interface IFoodActions
{
    float Saturation { get; }
    float MaximumSaturation { get; }
    event Action<SaturationChangedEvent> SaturationChanged;
    SessionActionResult StartEating(StartEatingCommand command);
    SessionActionResult CancelEating();
    SessionActionResult CompleteEating(StartEatingCommand command);
}

// Offline-only mutation used by the local health simulation. Online saturation
// is never spent or predicted by presentation code.
public interface ILocalSaturationActions
{
    bool TrySpendLocalSaturation(float amount);
}

// Offline-only lifecycle capability. Online death remains exclusively server-owned.
public interface ILocalLifeActions
{
    LocalLifeSnapshot LocalLife { get; }
    void SetLocalHealth(int health);
    SessionActionResult ApplyLocalDeath(Float3 position);
    SessionActionResult RespawnLocal();
}

public readonly struct LocalLifeSnapshot
{
    public readonly int Health;
    public readonly bool IsAlive;
    public readonly long RespawnAtUnixMilliseconds;

    public LocalLifeSnapshot(int health, bool isAlive, long respawnAtUnixMilliseconds)
    {
        Health = health;
        IsAlive = isAlive;
        RespawnAtUnixMilliseconds = respawnAtUnixMilliseconds;
    }
}

public readonly struct CraftItemCommand
{
    public readonly string RecipeId;
    public readonly ushort Count;
    public readonly string Station;

    public CraftItemCommand(string recipeId, ushort count, string station = "crafting_table")
    {
        RecipeId = recipeId;
        Count = count;
        Station = station;
    }
}

public interface ICraftingActions
{
    SessionActionResult CraftItem(CraftItemCommand command);
}

public sealed class ServerUiField
{
    private readonly LocalizedValue label;
    private readonly LocalizedValue value;
    public string Label => label.Text;
    public string Value => value.Text;
    public readonly string Source;

    public ServerUiField(string label, string value, string source,
        LocalizedValue localizedLabel = null, LocalizedValue localizedValue = null)
    {
        this.label = localizedLabel ?? new LocalizedValue(label, null, null);
        this.value = localizedValue ?? new LocalizedValue(value, null, null);
        Source = source ?? string.Empty;
    }
}

public sealed class ServerUiAction
{
    public readonly string Id;
    private readonly LocalizedValue text;
    public string Text => text.Text;
    public readonly bool Enabled;
    public readonly int RequiredItemCount;
    public readonly string Behavior;
    public readonly string Argument;

    public ServerUiAction(string id, string text, bool enabled, int requiredItemCount,
        string behavior, string argument, LocalizedValue localizedText = null)
    {
        Id = id;
        this.text = localizedText ?? new LocalizedValue(text, null, null);
        Enabled = enabled;
        RequiredItemCount = requiredItemCount;
        Behavior = behavior ?? "server";
        Argument = argument ?? string.Empty;
    }
}

public sealed class ServerUiItem
{
    public readonly bool IsEmpty;
    public readonly string Key;
    public readonly ushort ItemId;
    public readonly ItemComponents Components;
    private readonly LocalizedValue title;
    public string Title => title.Text;
    public readonly IReadOnlyList<ServerUiField> Fields;
    public readonly IReadOnlyList<ServerUiAction> Actions;

    public ServerUiItem(string key, ushort itemId, string title, ServerUiField[] fields, ServerUiAction[] actions,
        LocalizedValue localizedTitle = null, bool isEmpty = false, ItemComponents components = null)
    {
        IsEmpty = isEmpty;
        Key = key;
        ItemId = itemId;
        Components = components;
        this.title = localizedTitle ?? new LocalizedValue(title, null, null);
        Fields = fields ?? Array.Empty<ServerUiField>();
        Actions = actions ?? Array.Empty<ServerUiAction>();
    }
}

public sealed class ServerUiWindow
{
    public readonly string Id;
    public readonly string Template;
    private readonly LocalizedValue title;
    public string Title => title.Text;
    public readonly string Size;
    public readonly float CanvasWidth, CanvasHeight;
    private readonly LocalizedValue summary;
    public string Summary => summary.Text;
    public uint Revision { get; private set; }
    public readonly IReadOnlyList<ServerUiItem> Items;
    public readonly IReadOnlyList<ServerUiPrimitive> Primitives;
    public readonly IReadOnlyList<ServerUiPrimitive> ModalPrimitives;
    public readonly string FrameColor, FrameAsset, ModalColor;
    public readonly ServerUiChromeStyle TitleStyle, CloseStyle;
    public readonly string WindowAnchor;
    public readonly float WindowX, WindowY;

    public ServerUiWindow(string id, string template, string title, string size, string summary, uint revision,
        ServerUiItem[] items, LocalizedValue localizedTitle = null, LocalizedValue localizedSummary = null,
        ServerUiPrimitive[] primitives = null, ServerUiPrimitive[] modalPrimitives = null,
        float canvasWidth = 1240f, float canvasHeight = 720f,
        string frameColor = null, string frameAsset = null, string modalColor = null,
        ServerUiChromeStyle titleStyle = null, ServerUiChromeStyle closeStyle = null,
        string windowAnchor = null, float windowX = 0f, float windowY = 0f)
    {
        Id = id;
        Template = template;
        this.title = localizedTitle ?? new LocalizedValue(title, null, null);
        Size = size ?? "normal";
        CanvasWidth = canvasWidth;
        CanvasHeight = canvasHeight;
        this.summary = localizedSummary ?? new LocalizedValue(summary, null, null);
        Revision = revision;
        Items = items ?? Array.Empty<ServerUiItem>();
        Primitives = primitives ?? Array.Empty<ServerUiPrimitive>();
        ModalPrimitives = modalPrimitives ?? Array.Empty<ServerUiPrimitive>();
        FrameColor = frameColor; FrameAsset = frameAsset; ModalColor = modalColor;
        TitleStyle = titleStyle; CloseStyle = closeStyle;
        WindowAnchor = windowAnchor; WindowX = windowX; WindowY = windowY;
    }

    public ServerUiWindow WithPrimitives(uint revision, ServerUiPrimitive[] primitives,
        ServerUiPrimitive[] modalPrimitives) =>
        new ServerUiWindow(Id, Template, Title, Size, Summary, revision,
            new List<ServerUiItem>(Items).ToArray(), title, summary, primitives, modalPrimitives,
            CanvasWidth, CanvasHeight, FrameColor, FrameAsset, ModalColor, TitleStyle, CloseStyle,
            WindowAnchor, WindowX, WindowY);

    public void UpdateRevision(uint revision) => Revision = revision;
}

public sealed class ServerUiChromeStyle
{
    public string Anchor, Pivot, Align, Color, BackgroundColor, FontStyle, VerticalAlign, Asset, Text;
    public float X, Y, Width, Height, FontSize, Padding;
    public bool Hidden;
    public bool AutoSize;
    public float MinFontSize;
}

/// <summary>Bounded, presentation-only element. Domain meaning belongs to the server.</summary>
public sealed class ServerUiPrimitiveOptions
{
    public string ParentId, Asset, ContainerKind, InputType, Error, Tooltip, FilterInputId, Sort, FillDirection;
    public ItemComponents Components;
    public int ItemId, Count, Slot, Columns, SelectedIndex, Page, PageSize;
    public uint ContainerId;
    public float Value, Min, Max, Step, Spacing, TargetX, TargetZ, DurationSeconds, FillRate;
    public long EndsAt;
    public string[] Options, OptionsRu, OptionsEn;
    public bool Hidden, Pending, Required;
    public string Anchor, Pivot, TextColor, BackgroundColor, FontStyle, FontRole, VerticalAlign, PlatformOnly;
    public float Padding;
    public bool AutoSize;
    public float MinFontSize;
}

public sealed class ServerUiPrimitive
{
    public readonly string Id;
    public readonly string Kind;
    public readonly float X, Y, Width, Height, FontSize;
    private readonly LocalizedValue text;
    public string Text => text.Text;
    public readonly string Color, Align, Behavior, TargetWindowId, ActionId, Selection, InputId, ChangeActionId;
    public readonly bool Enabled;
    public readonly int MaxLength;
    public readonly string ParentId, Asset, ContainerKind, InputType, Error, Tooltip, FilterInputId, Sort, FillDirection;
    public readonly int ItemId, Count, Slot, Columns, SelectedIndex, Page, PageSize;
    public readonly ItemComponents Components;
    public readonly uint ContainerId;
    public readonly float Value, Min, Max, Step, Spacing, TargetX, TargetZ, DurationSeconds, FillRate;
    public readonly long EndsAt;
    public readonly string[] Options, OptionsRu, OptionsEn;
    public readonly bool Visible, Pending, Required;
    public readonly string Anchor, Pivot, TextColor, BackgroundColor, FontStyle, FontRole, VerticalAlign, PlatformOnly;
    public readonly float Padding;
    public readonly bool AutoSize;
    public readonly float MinFontSize;

    public ServerUiPrimitive(string id, string kind, float x, float y, float width, float height,
        string text, string color, float fontSize, string align, bool enabled, string behavior,
        string targetWindowId, string actionId, string selection, string inputId, int maxLength,
        LocalizedValue localizedText, string changeActionId = null,
        ServerUiPrimitiveOptions extra = null)
    {
        Id = id; Kind = kind; X = x; Y = y; Width = width; Height = height;
        this.text = localizedText ?? new LocalizedValue(text, null, null);
        Color = color; FontSize = fontSize; Align = align; Enabled = enabled;
        Behavior = behavior; TargetWindowId = targetWindowId; ActionId = actionId;
        Selection = selection; InputId = inputId; MaxLength = maxLength;
        ChangeActionId = changeActionId;
        ParentId = extra?.ParentId; Asset = extra?.Asset; ContainerKind = extra?.ContainerKind;
        InputType = extra?.InputType; Error = extra?.Error; Tooltip = extra?.Tooltip;
        FilterInputId = extra?.FilterInputId; Sort = extra?.Sort;
        FillDirection = extra?.FillDirection;
        ItemId = extra?.ItemId ?? 0; Count = extra?.Count ?? 0;
        Components = extra?.Components;
        ContainerId = extra?.ContainerId ?? 0; Slot = extra?.Slot ?? 0;
        Columns = extra?.Columns ?? 0; SelectedIndex = extra?.SelectedIndex ?? 0;
        Page = extra?.Page ?? 0; PageSize = extra?.PageSize ?? 0;
        Value = extra?.Value ?? 0f; Min = extra?.Min ?? 0f; Max = extra?.Max ?? 0f;
        Step = extra?.Step ?? 0f; Spacing = extra?.Spacing ?? 0f;
        TargetX = extra?.TargetX ?? 0f; TargetZ = extra?.TargetZ ?? 0f;
        DurationSeconds = extra?.DurationSeconds ?? 0f; EndsAt = extra?.EndsAt ?? 0;
        FillRate = extra?.FillRate ?? 0f;
        Options = extra?.Options ?? Array.Empty<string>();
        OptionsRu = extra?.OptionsRu ?? Array.Empty<string>();
        OptionsEn = extra?.OptionsEn ?? Array.Empty<string>();
        Visible = !(extra?.Hidden ?? false); Pending = extra?.Pending ?? false;
        Required = extra?.Required ?? false;
        Anchor = extra?.Anchor; Pivot = extra?.Pivot;
        PlatformOnly = extra?.PlatformOnly;
        TextColor = extra?.TextColor; BackgroundColor = extra?.BackgroundColor;
        FontStyle = extra?.FontStyle; FontRole = extra?.FontRole;
        VerticalAlign = extra?.VerticalAlign;
        Padding = extra?.Padding ?? 0f;
        AutoSize = extra?.AutoSize ?? false;
        MinFontSize = extra?.MinFontSize ?? 0f;
    }
}

public sealed class ServerUiEntryPoint
{
    public readonly string Id;
    public readonly string Template;
    public readonly string Zone;
    public readonly int Order;
    public readonly int Priority;
    private readonly LocalizedValue text;
    public string Text => text.Text;
    public readonly string Icon;
    public readonly string Behavior;
    public readonly string TargetWindowId;
    public readonly string RecommendedHotkey;
    public readonly string PlatformOnly;
    public readonly ServerUiHotkeyHint HotkeyHint;
    public readonly ServerUiChromeStyle Style;

    public ServerUiEntryPoint(string id, string template, string zone, int order, int priority, string text,
        string icon, string behavior, string targetWindowId, string recommendedHotkey,
        LocalizedValue localizedText = null, ServerUiChromeStyle style = null,
        string platformOnly = null, ServerUiHotkeyHint hotkeyHint = null)
    {
        Id = id;
        Template = template;
        Zone = zone;
        Order = order;
        Priority = priority;
        this.text = localizedText ?? new LocalizedValue(text, null, null);
        Style = style;
        Icon = icon ?? string.Empty;
        Behavior = behavior;
        TargetWindowId = targetWindowId;
        RecommendedHotkey = recommendedHotkey ?? string.Empty;
        PlatformOnly = platformOnly;
        HotkeyHint = hotkeyHint;
    }
}

public sealed class ServerUiHotkeyHint
{
    private readonly LocalizedValue text;
    public string Text => text.Text;
    public string PlatformOnly, Anchor, Pivot, FontRole, FontStyle, Align;
    public string TextColor, BorderColor, BackgroundColor;
    public float X, Y, Width, Height, FontSize, MinFontSize, BorderWidth, Padding;
    public bool AutoSize;

    public ServerUiHotkeyHint(LocalizedValue text) { this.text = text; }
}

public sealed class ServerUiBuiltInButton
{
    public readonly string Id;
    public readonly ServerUiHotkeyHint HotkeyHint;
    public ServerUiBuiltInButton(string id, ServerUiHotkeyHint hotkeyHint)
    { Id = id; HotkeyHint = hotkeyHint; }
}

public sealed class ServerUiHudWidget
{
    public readonly string Id, Zone, Anchor, Pivot, PlatformOnly;
    public readonly int Order, Priority;
    public readonly float X, Y;
    public readonly ServerUiWindow Canvas;

    public ServerUiHudWidget(string id, string zone, int order, int priority,
        string anchor, string pivot, float x, float y, ServerUiWindow canvas, string platformOnly = null)
    {
        Id = id; Zone = zone; Order = order; Priority = priority;
        Anchor = anchor; Pivot = pivot; X = x; Y = y; Canvas = canvas;
        PlatformOnly = platformOnly;
    }
}

public interface IServerUiSession
{
    event Action<string> ServerUiNavigationRequested;
    long Coins { get; }
    IReadOnlyList<ServerUiWindow> ServerUiWindows { get; }
    IReadOnlyList<ServerUiEntryPoint> ServerUiEntryPoints { get; }
    IReadOnlyList<ServerUiBuiltInButton> ServerUiBuiltInButtons { get; }
    IReadOnlyList<ServerUiHudWidget> ServerUiHudWidgets { get; }
    event Action ServerUiChanged;
    bool TryGetServerUiWindow(string windowId, out ServerUiWindow window);
    SessionActionResult InvokeServerUiAction(string windowId, uint revision, string actionId, string selection);
}

public interface IWorldActions
{
    event Action<BlockChangedEvent> BlockChanged;

    SessionActionResult StartBreaking(StartBreakingCommand command);
    SessionActionResult CancelBreaking();
    SessionActionResult CompleteBreaking(CompleteBreakingCommand command);
    SessionActionResult PlaceBlock(PlaceBlockCommand command);

}

public interface IDynamiteActions
{
    SessionActionResult UseDynamite(BlockPosition position);
}

public interface IDoorActions
{
    SessionActionResult UseDoor(BlockPosition position);
}

public interface IInventoryActions
{
    IInventorySession Inventory { get; }
    ContainerCollection Containers { get; }
    SessionActionResult MoveItem(ContainerMoveCommand command);
    SessionActionResult DropSelectedItem(DropSelectedItemCommand command);
}

/// <summary>Optional sink for items that no longer fit after a local save format shrinks.</summary>
public interface ILegacyInventoryOverflowSink
{
    bool TryDropLegacyInventoryOverflow(InventoryItem item);
}

public readonly struct DropSelectedItemCommand
{
    public readonly Float3 Origin;
    public readonly Float3 Direction;
    public readonly bool DropAll;
    public DropSelectedItemCommand(Float3 origin, Float3 direction, bool dropAll)
    { Origin = origin; Direction = direction; DropAll = dropAll; }
}

public interface IContainerSessionActions
{
    event Action<ContainerAddress> ContainerOpened;
    event Action<ContainerAddress> ContainerClosed;
    SessionActionResult OpenContainer(ContainerAddress address);
    SessionActionResult OpenBlockContainer(BlockPosition position);
    SessionActionResult CloseContainer(ContainerAddress address);
}

public readonly struct FurnaceStateEvent
{
    public readonly uint ContainerId;
    public readonly uint Revision;
    public readonly double BurnRemainingMs, BurnTotalMs, CookProgressMs, CookTotalMs;
    public FurnaceStateEvent(uint containerId, uint revision, double burnRemainingMs, double burnTotalMs, double cookProgressMs, double cookTotalMs)
    { ContainerId = containerId; Revision = revision; BurnRemainingMs = burnRemainingMs; BurnTotalMs = burnTotalMs; CookProgressMs = cookProgressMs; CookTotalMs = cookTotalMs; }
}

public interface IFurnaceStateSource
{
    event Action<FurnaceStateEvent> FurnaceStateChanged;
}

public interface IItemSelection
{
    Items SelectedItem { get; }
    ItemComponents SelectedComponents { get; }
    event Action<Items> MiningItemChanged;
}

public interface IBlockBreakStatus
{
    bool IsBreaking { get; }
}

public interface IEntitySource
{
    event Action<EntityStateEvent> EntityStateChanged;
    event Action<uint> EntityRemoved;
    event Action<EntityDamagedEvent> EntityDamaged;
    event Action<EntityRespawnedEvent> EntityRespawned;
    event Action<EntityPositionCorrectionEvent> EntityPositionCorrected;
    event Action<EntityEquipmentEvent> EntityEquipmentChanged;
    event Action<EntityHealthEvent> EntityHealthChanged;
    uint LocalEntityId { get; }
}
public readonly struct EntityHealthEvent
{
    public readonly uint EntityId; public readonly ushort Health;
    public EntityHealthEvent(uint entityId, ushort health) { EntityId = entityId; Health = health; }
}
public readonly struct DropEntityEvent
{
    public readonly uint Id; public readonly ushort ItemId, Count; public readonly Float3 Position, Velocity;
    public readonly bool Resting, HasMotion;
    public DropEntityEvent(uint id, ushort itemId, ushort count, Float3 position,
        Float3 velocity = default, bool resting = false, bool hasMotion = false)
    { Id = id; ItemId = itemId; Count = count; Position = position;
      Velocity = velocity; Resting = resting; HasMotion = hasMotion; }
}
public readonly struct DropMotionEvent
{
    public readonly uint Id; public readonly Float3 Position, Velocity; public readonly bool Resting;
    public DropMotionEvent(uint id, Float3 position, Float3 velocity, bool resting)
    { Id = id; Position = position; Velocity = velocity; Resting = resting; }
}
public readonly struct DropPickupEvent
{
    public readonly uint PickerEntityId;
    public readonly Float3 Position;
    public DropPickupEvent(uint pickerEntityId, Float3 position)
    { PickerEntityId = pickerEntityId; Position = position; }
}
public interface IDropEntitySource
{
    event Action<DropEntityEvent> DropSpawned;
    event Action<uint> DropRemoved;
    event Action<DropMotionEvent> DropMotionChanged;
    event Action<DropPickupEvent> DropPickedUp;
}
public readonly struct EntityEquipmentEvent
{
    public readonly uint EntityId;
    public readonly ushort[] ItemIds;
    public readonly ushort HeldItemId;
    public readonly byte GlintFlags;
    public EntityEquipmentEvent(uint entityId, ushort[] itemIds, ushort heldItemId, byte glintFlags = 0)
    { EntityId = entityId; ItemIds = itemIds; HeldItemId = heldItemId; GlintFlags = glintFlags; }
}
public readonly struct EntityRespawnedEvent
{
    public readonly uint EntityId; public readonly Float3 Position; public readonly ushort Health;
    public EntityRespawnedEvent(uint entityId, Float3 position, ushort health) { EntityId = entityId; Position = position; Health = health; }
}
public readonly struct EntityPositionCorrectionEvent
{
    public readonly uint EntityId; public readonly Float3 Position;
    public EntityPositionCorrectionEvent(uint entityId, Float3 position) { EntityId = entityId; Position = position; }
}

public readonly struct EntityDamagedEvent
{
    public readonly uint AttackerId, TargetId;
    public readonly byte Damage;
    public readonly ushort RemainingHealth;
    public readonly Float3 Knockback;
    public EntityDamagedEvent(uint attackerId, uint targetId, byte damage, ushort remainingHealth, Float3 knockback)
    { AttackerId = attackerId; TargetId = targetId; Damage = damage; RemainingHealth = remainingHealth; Knockback = knockback; }
}

public interface IPresentationSource
{
    event Action<SessionActionRejectedEvent> ActionRejected;
}

// Composition-only aggregate. Gameplay consumers must depend on the narrow
// capability they use instead of taking the complete session contract.
public interface IGameSession : ISessionLifecycle, IWorldActions, IInventoryActions, ICombatActions,
    ICraftingActions, IContainerSessionActions, IEntitySource, IDropEntitySource, IPresentationSource, IFoodActions
{
}

public readonly struct InventorySlotState
{
    public readonly ushort ItemId;
    public readonly ushort Count;

    public InventorySlotState(ushort itemId, ushort count)
    {
        ItemId = itemId;
        Count = count;
    }
}

public interface IInventorySession
{
    event Action<int, InventorySlotState> SlotChanged;
    event Action<int> SelectedSlotChanged;
    int SlotCount { get; }
    int SelectedSlot { get; }
    bool IsServerAuthoritative { get; }
    InventorySlotState GetSlot(int slot);
    ItemComponents GetSlotComponents(int slot);
    void SelectSlot(int slot);
}

public interface IChunkSource
{
    void RequestChunk(int chunkX, int chunkZ);
    bool TryTakeChunk(int chunkX, int chunkZ, out ushort[] voxels);
    void ForgetChunk(int chunkX, int chunkZ);
}
