using System;
using System.Text;
using UnityEngine;

public enum BinaryOpcode : byte
{
    Ping = 1,
    Pong = 2,
    PlayerTransform = 10,
    PlayerState = 11,
    PlayerDespawn = 12,
    PlayerStateBatch = 13,
    BlockChanged = 20,
    ChunkSnapshot = 21,
    StartBreaking = 22,
    CancelBreaking = 23,
    CompleteBreaking = 24,
    PlaceBlock = 25,
    ChunkRequest = 26,
    ChunkRelease = 27,
    BlockChangedBatch = 28,
    SelectHotbarSlot = 29,
    ContainerSlotChanged = 30,
    ContainerMove = 31,
    ContainerSnapshot = 32,
    AttackEntity = 33,
    EntityDamaged = 34,
    EntityRespawned = 35,
    EntityEquipment = 36,
    DropSpawned = 37,
    DropDespawned = 38,
    DropSelectedItem = 39,
    AuthoritativePosition = 40,
    EntityHealth = 41,
    StartEating = 42,
    CancelEating = 43,
    CompleteEating = 44,
    SaturationState = 45,
    UseDynamite = 46,
    DropMotionBatch = 47,
    DropChangeBatch = 48,
    DropPickedUp = 49
}

public static class PlayerPoseFlags
{
    public const byte Sprinting = 2;
    public const byte Breaking = 4;
    public const byte Swinging = 8;
}

public readonly struct DropEntityPacket
{
    public readonly uint Id; public readonly ushort ItemId, Count; public readonly Vector3 Position;
    public readonly Vector3 Velocity;
    public readonly bool Resting, HasMotion;
    public DropEntityPacket(uint id, ushort itemId, ushort count, Vector3 position,
        Vector3 velocity = default, bool resting = false, bool hasMotion = false)
    { Id = id; ItemId = itemId; Count = count; Position = position;
      Velocity = velocity; Resting = resting; HasMotion = hasMotion; }
}
public readonly struct DropPickupPacket
{
    public readonly uint PickerEntityId;
    public readonly Vector3 Position;
    public DropPickupPacket(uint pickerEntityId, Vector3 position)
    { PickerEntityId = pickerEntityId; Position = position; }
}

public readonly struct DropMotionPacket
{
    public readonly uint Id;
    public readonly Vector3 Position, Velocity;
    public readonly bool Resting;
    public DropMotionPacket(uint id, Vector3 position, Vector3 velocity, bool resting)
    { Id = id; Position = position; Velocity = velocity; Resting = resting; }
}

public readonly struct DropChangePacket
{
    public readonly bool Removed;
    public readonly uint Id;
    public readonly DropEntityPacket Drop;
    public DropChangePacket(uint id) { Removed = true; Id = id; Drop = default; }
    public DropChangePacket(DropEntityPacket drop) { Removed = false; Id = drop.Id; Drop = drop; }
}

public readonly struct EntityDamagedPacket
{
    public readonly uint AttackerId, TargetId;
    public readonly byte Damage;
    public readonly ushort RemainingHealth;
    public readonly Vector3 Knockback;
    public EntityDamagedPacket(uint attackerId, uint targetId, byte damage, ushort remainingHealth, Vector3 knockback)
    { AttackerId = attackerId; TargetId = targetId; Damage = damage; RemainingHealth = remainingHealth; Knockback = knockback; }
}
public readonly struct EntityRespawnedPacket
{
    public readonly uint EntityId; public readonly Vector3 Position; public readonly ushort Health;
    public EntityRespawnedPacket(uint entityId, Vector3 position, ushort health) { EntityId = entityId; Position = position; Health = health; }
}
public readonly struct EntityHealthPacket
{
    public readonly uint EntityId; public readonly ushort Health;
    public EntityHealthPacket(uint entityId, ushort health) { EntityId = entityId; Health = health; }
}
public readonly struct SaturationStatePacket
{
    public readonly float Current;
    public readonly float Maximum;
    public SaturationStatePacket(float current, float maximum) { Current = current; Maximum = maximum; }
}
public readonly struct AuthoritativePositionPacket
{
    public readonly uint EntityId; public readonly Vector3 Position;
    public AuthoritativePositionPacket(uint entityId, Vector3 position) { EntityId = entityId; Position = position; }
}
public readonly struct EntityEquipmentPacket
{
    public readonly uint EntityId;
    public readonly ushort[] ItemIds;
    public readonly ushort HeldItemId;
    public readonly byte GlintFlags;
    public EntityEquipmentPacket(uint entityId, ushort[] itemIds, ushort heldItemId, byte glintFlags)
    { EntityId = entityId; ItemIds = itemIds; HeldItemId = heldItemId; GlintFlags = glintFlags; }
}

[Serializable]
public sealed class JsonInventorySlot
{
    public ushort itemId;
    public ushort count;
}

public readonly struct ContainerSlotChangedPacket
{
    public readonly ContainerAddress Container;
    public readonly uint Revision;
    public readonly ushort Slot;
    public readonly ushort ItemId;
    public readonly ushort Count;
    public readonly ItemComponents Components;

    public ContainerSlotChangedPacket(ContainerAddress container, uint revision, ushort slot, ushort itemId, ushort count,
        ItemComponents components)
    {
        Container = container;
        Revision = revision;
        Slot = slot;
        ItemId = itemId;
        Count = count;
        Components = components;
    }
}

public readonly struct ContainerSnapshotPacket
{
    public readonly ContainerAddress Container;
    public readonly uint Revision;
    public readonly byte SelectedHotbarSlot;
    public readonly InventoryItem[] Slots;

    public ContainerSnapshotPacket(ContainerAddress container, uint revision, byte selectedHotbarSlot, InventoryItem[] slots)
    {
        Container = container;
        Revision = revision;
        SelectedHotbarSlot = selectedHotbarSlot;
        Slots = slots;
    }
}

public readonly struct ChunkSnapshotPacket
{
    public readonly int ChunkX;
    public readonly int ChunkZ;
    public readonly uint Revision;
    public readonly uint Generation;
    public readonly ushort[] Voxels;

    public ChunkSnapshotPacket(int chunkX, int chunkZ, uint revision, uint generation, ushort[] voxels)
    {
        ChunkX = chunkX;
        ChunkZ = chunkZ;
        Revision = revision;
        Generation = generation;
        Voxels = voxels;
    }
}

public readonly struct BlockChangedPacket
{
    public readonly BlockPosition Position;
    public readonly ushort Voxel;

    public BlockChangedPacket(BlockPosition position, ushort voxel)
    {
        Position = position;
        Voxel = voxel;
    }
}

public readonly struct PlayerStatePacket
{
    public readonly uint EntityId;
    public readonly uint ClientTick;
    public readonly Vector3 Position;
    public readonly Vector3 Velocity;
    public readonly float Yaw;
    public readonly float Pitch;
    public readonly byte Flags;

    public PlayerStatePacket(
        uint entityId,
        uint clientTick,
        Vector3 position,
        Vector3 velocity,
        float yaw,
        float pitch,
        byte flags)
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

public readonly struct BinaryPacketHeader
{
    public readonly byte Version;
    public readonly BinaryOpcode Opcode;
    public readonly byte Flags;
    public readonly uint Sequence;

    public BinaryPacketHeader(byte version, BinaryOpcode opcode, byte flags, uint sequence)
    {
        Version = version;
        Opcode = opcode;
        Flags = flags;
        Sequence = sequence;
    }
}

[Serializable]
public sealed class JsonJoinPayload
{
    public string guestPlayerId;
    public string guestToken;
    public string sessionTicket;
    public string[] capabilities;
    public string clientBuild;
    public string platform;
    public string deviceType;
    public string language;
}

[Serializable]
public sealed class JsonCraftPayload
{
    public string recipeId;
    public ushort count;
    public string station;
}

[Serializable]
public sealed class JsonLocalizedText
{
    public string ru;
    public string en;
}

[Serializable]
public sealed class JsonTutorialStep
{
    public string id;
    public JsonLocalizedText textI18n;
    public JsonLocalizedText mobileTextI18n;
    public string condition;
    public int amount;
    public int[] itemIds;
    public string componentKey;
    public string componentValue;
    public string windowId;
    public string listingId;
}

[Serializable]
public sealed class JsonServerUiField
{
    public string label;
    public JsonLocalizedText labelI18n;
    public string value;
    public JsonLocalizedText valueI18n;
    public string source;
}

[Serializable]
public sealed class JsonServerUiAction
{
    public string id;
    public string text;
    public JsonLocalizedText textI18n;
    public bool enabled;
    public int requiredItemCount;
    public string behavior;
    public string argument;
}

[Serializable]
public sealed class JsonServerUiItem
{
    public string kind;
    public string key;
    public ushort itemId;
    public string componentsNbt;
    public string title;
    public JsonLocalizedText titleI18n;
    public JsonServerUiField[] fields;
    public JsonServerUiAction[] actions;
}

[Serializable]
public sealed class JsonServerUiWindow
{
    public string id;
    public string template;
    public string title;
    public JsonLocalizedText titleI18n;
    public string size;
    public float width;
    public float height;
    public string summary;
    public JsonLocalizedText summaryI18n;
    public JsonServerUiItem[] items;
    public JsonServerUiPrimitive[] primitives;
    public JsonServerUiPrimitive[] modalPrimitives;
    public string frameColor;
    public string frameAsset;
    public string modalColor;
    public JsonServerUiChromeStyle titleStyle;
    public JsonServerUiChromeStyle closeStyle;
    public string windowAnchor;
    public float windowX;
    public float windowY;
}

[Serializable]
public sealed class JsonServerUiWindowPatch
{
    public string id;
    public JsonServerUiPrimitive[] primitives;
    public JsonServerUiPrimitive[] modalPrimitives;
}

[Serializable]
public sealed class JsonServerUiChromeStyle
{
    public string anchor;
    public string pivot;
    public float x, y, width, height, fontSize, padding;
    public string align, color, backgroundColor, fontStyle, verticalAlign, asset, text;
    public bool hidden;
    public bool autoSize;
    public float minFontSize;
}

[Serializable]
public sealed class JsonServerUiPrimitive
{
    public string id;
    public string platformOnly;
    public string kind;
    public float x;
    public float y;
    public float width;
    public float height;
    public string text;
    public JsonLocalizedText textI18n;
    public string color;
    public float fontSize;
    public bool autoSize;
    public float minFontSize;
    public string align;
    public bool enabled;
    public string behavior;
    public string targetWindowId;
    public string actionId;
    public string selection;
    public string inputId;
    public int maxLength;
    public string changeActionId;
    public string parentId;
    public string asset;
    public int itemId;
    public string componentsNbt;
    public int count;
    public string containerKind;
    public uint containerId;
    public int slot;
    public float value;
    public float fillRate;
    public string fillDirection;
    public float min;
    public float max;
    public float step;
    public int columns;
    public float spacing;
    public string filterInputId;
    public string sort;
    public int page;
    public int pageSize;
    public string[] options;
    public JsonServerUiOptionLabels optionsI18n;
    public int selectedIndex;
    public float targetX;
    public float targetZ;
    public long endsAt;
    public float durationSeconds;
    public bool hidden;
    public bool pending;
    public bool required;
    public string inputType;
    public string error;
    public string tooltip;
    public string anchor;
    public string pivot;
    public string textColor;
    public string backgroundColor;
    public string fontStyle;
    public string fontRole;
    public string verticalAlign;
    public float padding;
}

[Serializable]
public sealed class JsonServerUiOptionLabels
{
    public string[] ru;
    public string[] en;
}

[Serializable]
public sealed class JsonServerUiEntryPoint
{
    public string id;
    public string template;
    public string zone;
    public int order;
    public int priority;
    public string text;
    public JsonLocalizedText textI18n;
    public string icon;
    public string behavior;
    public string targetWindowId;
    public string recommendedHotkey;
    public string platformOnly;
    public JsonServerUiHotkeyHint hotkeyHint;
    public JsonServerUiChromeStyle style;
}

[Serializable]
public sealed class JsonServerUiHotkeyHint
{
    public string text;
    public JsonLocalizedText textI18n;
    public string platformOnly, anchor, pivot, fontRole, fontStyle, align;
    public string textColor, borderColor, backgroundColor;
    public float x, y, width, height, fontSize, minFontSize, borderWidth, padding;
    public bool autoSize;
}

[Serializable]
public sealed class JsonServerUiBuiltInButton
{
    public string id;
    public JsonServerUiHotkeyHint hotkeyHint;
}

[Serializable]
public sealed class JsonServerUiHudWidget
{
    public string id, zone, anchor, pivot, frameColor, frameAsset, platformOnly;
    public int order, priority;
    public float x, y, width, height;
    public JsonServerUiPrimitive[] primitives;
}

[Serializable]
public sealed class JsonServerUiActionPayload
{
    public string windowId;
    public uint revision;
    public string actionId;
    public string selection;
}

[Serializable]
public sealed class JsonPlayerListEntry
{
    public string playerId;
    public string nickname;
    public uint entityId;
}

[Serializable]
public sealed class JsonChatMessage
{
    public string playerId;
    public string nickname;
    public uint entityId;
    public string text;
    public JsonLocalizedText textI18n;
    public string textColor;
    public string highlightText;
    public string highlightColor;
    public double sentAt;
}

[Serializable]
public sealed class JsonChatPayload
{
    public string text;
}

[Serializable]
public sealed class JsonChatRequest
{
    public int v = NetworkProtocol.Version;
    public string type = "chat";
    public uint requestId;
    public JsonChatPayload payload;
}

[Serializable]
public sealed class JsonRecipeDefinition
{
    public string key;
    public string group;
    public string type;
    public string station;
    public JsonRecipeStackDefinition[] ingredients;
    public JsonRecipeStackDefinition result;
}

[Serializable]
public sealed class JsonRecipeStackDefinition
{
    public int itemId;
    public int count;
}

[Serializable]
public sealed class JsonWelcomePayload
{
    public string text;
    public JsonLocalizedText textI18n;
    public string textColor;
    public string highlightText;
    public string highlightColor;
    public JsonChatMessage[] messages;
    public JsonPlayerListEntry[] players;
    public string sessionId;
    public string playerId;
    public string nickname;
    public string guestToken;
    public uint entityId;
    public double serverTime;
    public string message;
    public JsonLocalizedText messageI18n;
    public string code;
    public int opcode;
    public bool applied;
    public int expectedVersion;
    public int selectedHotbarSlot;
    public JsonInventorySlot[] slots;
    public uint revision;
    public string id;
    public string eventId;
    public string placement;
    public string placementId;
    public string windowId;
    public string openId;
    public string version;
    public string minecraftVersion;
    public string sha256;
    public string baseSha256;
    public JsonRecipeDefinition[] recipes;
    public string[] capabilities;
    public string[] requirements;
    public int containerKind;
    public uint containerId;
    public int x;
    public int y;
    public int z;
    public string tier;
    public int radius;
    public int goldRadius;
    public int diamondRadius;
    public int netheriteRadius;
    public double endsAt;
    public int chestCount;
    public uint dynamiteId;
    public float positionX;
    public float positionY;
    public float positionZ;
    public double fuseAt;
    public double fuseDurationMs;
    public double burnRemainingMs;
    public double burnTotalMs;
    public double cookProgressMs;
    public double cookTotalMs;
    public bool isBurning;
    public bool isCooking;
    public uint uiRevision;
    public uint baseRevision;
    public long coins;
    public string rootWindowId;
    public string openWindowId;
    public JsonServerUiWindow[] windows;
    public string[] removedWindowIds;
    public JsonServerUiWindowPatch[] windowPatches;
    public JsonServerUiEntryPoint[] entryPoints;
    public JsonServerUiBuiltInButton[] builtInButtons;
    public string[] removedEntryPointIds;
    public JsonServerUiHudWidget[] hudWidgets;
    public string[] removedHudWidgetIds;
    public JsonEventUiEntry[] events;
    public string packId;
    public int packVersion;
    public JsonLocalizedText tutorialHintI18n;
    public JsonLocalizedText tutorialHintMobileI18n;
    public JsonTutorialStep[] steps;
    public int chunkX;
    public int chunkZ;
    public uint generation;
    public JsonWorldDisplay[] displays;
    public JsonWorldDisplay display;
}

[Serializable]
public sealed class JsonWorldDisplay
{
    public string id;
    public JsonWorldDisplayPosition position;
    public float width;
    public float height;
    public JsonWorldDisplayOrientation orientation;
    public string backgroundColor;
    public JsonWorldDisplayText[] texts;
    public int chunkX;
    public int chunkZ;
    public uint revision;
}

[Serializable]
public sealed class JsonWorldDisplayPosition
{
    public float x;
    public float y;
    public float z;
}

[Serializable]
public sealed class JsonWorldDisplayOrientation
{
    public string mode;
    public float yaw;
    public float pitch;
    public float roll;
}

[Serializable]
public sealed class JsonWorldDisplayText
{
    public float x;
    public float y;
    public float width;
    public float height;
    public string text;
    public JsonLocalizedText textI18n;
    public float fontSize;
    public bool bold;
    public bool italic;
    public string color;
    public string align;
    public float characterSpacing;
    public float lineSpacing;
    public bool wrap;
}

[Serializable]
public sealed class JsonEventUiEntry
{
    public string id;
    public string kind;
    public string template;
    public string zone;
    public float width;
    public float height;
    public string background;
    public string backgroundTint;
    public JsonEventUiPrimitive[] primitives;
    public bool hasTarget;
    public int targetX;
    public int targetY;
    public int targetZ;
    public string title;
    public JsonLocalizedText titleI18n;
    public string description;
    public JsonLocalizedText descriptionI18n;
    public bool hasLocation;
    public int x;
    public int y;
    public int z;
    public double endsAt;
    public bool hasDeadline;
    public int order;
}

[Serializable]
public sealed class JsonEventUiPrimitive
{
    public string kind;
    public float x;
    public float y;
    public float width;
    public float height;
    public float fontSize;
    public float minFontSize;
    public bool bold;
    public bool italic;
    public bool underline;
    public string color;
    public string align;
    public float characterSpacing;
    public float lineSpacing;
    public bool autoSize;
    public bool wrap;
}

[Serializable]
public sealed class JsonNetworkMessage
{
    public int v = NetworkProtocol.Version;
    public string type;
    public uint requestId;
    public JsonJoinPayload payload;
}

[Serializable]
public sealed class JsonAdMessage
{
    public int v = NetworkProtocol.Version;
    public string type;
    public uint requestId;
    public JsonAdPayload payload;
}

[Serializable]
public sealed class JsonAdPayload
{
    public string id;
    public string placementId;
    public string result;
}

[Serializable]
public sealed class JsonUiOpenedMessage
{
    public int v = NetworkProtocol.Version;
    public string type = "ui_opened";
    public uint requestId;
    public JsonUiOpenedPayload payload;
}

[Serializable]
public sealed class JsonUiOpenedPayload
{
    public string windowId;
    public string openId;
}

[Serializable]
public sealed class JsonCraftMessage
{
    public int v = NetworkProtocol.Version;
    public string type;
    public uint requestId;
    public JsonCraftPayload payload;
}

[Serializable]
public sealed class JsonServerUiActionMessage
{
    public int v = NetworkProtocol.Version;
    public string type = "ui_action";
    public uint requestId;
    public JsonServerUiActionPayload payload;
}

[Serializable]
public sealed class JsonNetworkResponse
{
    public int v;
    public string type;
    public uint requestId;
    public JsonWelcomePayload payload;
}

public static class NetworkProtocol
{
    public const byte Version = 1;
    public const byte BinaryMagic = 0xB7;
    public const int BinaryHeaderSize = 8;
    public const int PlayerTransformPayloadSize = 37;
    public const int PlayerStatePayloadSize = 41;
    public const int PlayerDespawnPayloadSize = 4;
    public const int BlockPositionPayloadSize = 12;
    public const int BlockChangedPayloadSize = 14;
    public const int ChunkRequestPayloadSize = 12;
    public const int ChunkSnapshotHeaderSize = 20;
    public const int ContainerSlotChangedBasePayloadSize = 19;
    public const int ContainerMovePayloadSize = 25;
    public const int AuthoritativePositionPayloadSize = 16;

    public static string CreateJoinJson(string guestPlayerId, string guestToken, uint requestId,
        string sessionTicket = "", string clientBuild = "", string platform = "",
        string deviceType = "", string language = "")
    {
        return JsonUtility.ToJson(new JsonNetworkMessage
        {
            type = "join",
            requestId = requestId,
            payload = new JsonJoinPayload
            {
                guestPlayerId = guestPlayerId,
                guestToken = guestToken,
                sessionTicket = sessionTicket,
                capabilities = SessionCapabilities.Client,
                clientBuild = clientBuild,
                platform = platform,
                deviceType = deviceType,
                language = language
            }
        });
    }

    public static string CreateCraftJson(string recipeId, ushort count, string station, uint requestId)
    {
        return JsonUtility.ToJson(new JsonCraftMessage
        {
            type = "craft",
            requestId = requestId,
            payload = new JsonCraftPayload { recipeId = recipeId, count = count, station = station }
        });
    }

    public static string CreateCraftJson(string recipeId, ushort count, uint requestId) =>
        CreateCraftJson(recipeId, count, "crafting_table", requestId);

    public static string CreateChatJson(string text, uint requestId)
    {
        return JsonUtility.ToJson(new JsonChatRequest
        {
            requestId = requestId,
            payload = new JsonChatPayload { text = text }
        });
    }

    public static string CreateServerUiActionJson(string windowId, uint revision, string actionId, string selection,
        uint requestId)
    {
        return JsonUtility.ToJson(new JsonServerUiActionMessage
        {
            requestId = requestId,
            payload = new JsonServerUiActionPayload
            {
                windowId = windowId,
                revision = revision,
                actionId = actionId,
                selection = selection
            }
        });
    }

    public static string CreatePlayerListJson(uint requestId) =>
        "{\"v\":1,\"type\":\"player_list\",\"requestId\":" + requestId + "}";

    public static string CreateTutorialPackRequestJson(uint requestId) =>
        "{\"v\":1,\"type\":\"tutorial_pack_request\",\"requestId\":" + requestId + "}";

    public static string CreateServerUiResyncJson(uint requestId) =>
        "{\"v\":1,\"type\":\"ui_resync\",\"requestId\":" + requestId + "}";

    public static bool IsJson(byte[] data)
    {
        if (data == null)
            return false;

        for (int i = 0; i < data.Length; i++)
        {
            byte value = data[i];
            if (value == (byte)' ' || value == (byte)'\t' || value == (byte)'\r' || value == (byte)'\n')
                continue;

            return value == (byte)'{';
        }

        return false;
    }

    public static bool SupportsRequirements(string[] supportedCapabilities, string[] requirements)
    {
        if (requirements == null || requirements.Length == 0)
            return true;
        if (supportedCapabilities == null)
            return false;

        for (int i = 0; i < requirements.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(requirements[i]) ||
                Array.IndexOf(supportedCapabilities, requirements[i]) < 0)
                return false;
        }
        return true;
    }

    public static JsonNetworkResponse DecodeJson(byte[] data)
    {
        return JsonUtility.FromJson<JsonNetworkResponse>(Encoding.UTF8.GetString(data));
    }

    public static byte[] CreatePing(uint sequence, double clientTimeMilliseconds)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.Ping, sequence, sizeof(double));
        WriteDouble(packet, BinaryHeaderSize, clientTimeMilliseconds);
        return packet;
    }

    public static byte[] CreatePlayerTransform(
        uint sequence,
        uint clientTick,
        Vector3 position,
        Vector3 velocity,
        float yaw,
        float pitch,
        byte flags)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.PlayerTransform, sequence, PlayerTransformPayloadSize);
        int offset = BinaryHeaderSize;
        WriteUInt32(packet, offset, clientTick);
        WriteFloat(packet, offset + 4, position.x);
        WriteFloat(packet, offset + 8, position.y);
        WriteFloat(packet, offset + 12, position.z);
        WriteFloat(packet, offset + 16, velocity.x);
        WriteFloat(packet, offset + 20, velocity.y);
        WriteFloat(packet, offset + 24, velocity.z);
        WriteFloat(packet, offset + 28, yaw);
        WriteFloat(packet, offset + 32, pitch);
        packet[offset + 36] = flags;
        return packet;
    }

    public static bool TryReadPlayerState(byte[] data, out PlayerStatePacket state)
    {
        state = default;
        if (data == null || data.Length != BinaryHeaderSize + PlayerStatePayloadSize)
            return false;

        int offset = BinaryHeaderSize;
        uint entityId = ReadUInt32(data, offset);
        uint clientTick = ReadUInt32(data, offset + 4);
        var position = new Vector3(
            ReadFloat(data, offset + 8),
            ReadFloat(data, offset + 12),
            ReadFloat(data, offset + 16));
        var velocity = new Vector3(
            ReadFloat(data, offset + 20),
            ReadFloat(data, offset + 24),
            ReadFloat(data, offset + 28));
        float yaw = ReadFloat(data, offset + 32);
        float pitch = ReadFloat(data, offset + 36);
        byte flags = data[offset + 40];

        if (!IsFinite(position) || !IsFinite(velocity) || !IsFinite(yaw) || !IsFinite(pitch))
            return false;

        state = new PlayerStatePacket(entityId, clientTick, position, velocity, yaw, pitch, flags);
        return true;
    }

    public static bool TryReadPlayerStateBatch(byte[] data, out PlayerStatePacket[] states)
    {
        states = null;
        if (data == null || data.Length < BinaryHeaderSize + 2)
            return false;
        int count = ReadUInt16(data, BinaryHeaderSize);
        if (data.Length != BinaryHeaderSize + 2 + count * PlayerStatePayloadSize)
            return false;
        states = new PlayerStatePacket[count];
        int offset = BinaryHeaderSize + 2;
        for (int i = 0; i < count; i++, offset += PlayerStatePayloadSize)
        {
            uint entityId = ReadUInt32(data, offset);
            uint clientTick = ReadUInt32(data, offset + 4);
            var position = new Vector3(ReadFloat(data, offset + 8), ReadFloat(data, offset + 12), ReadFloat(data, offset + 16));
            var velocity = new Vector3(ReadFloat(data, offset + 20), ReadFloat(data, offset + 24), ReadFloat(data, offset + 28));
            float yaw = ReadFloat(data, offset + 32);
            float pitch = ReadFloat(data, offset + 36);
            byte flags = data[offset + 40];
            if (!IsFinite(position) || !IsFinite(velocity) || !IsFinite(yaw) || !IsFinite(pitch))
                return false;
            states[i] = new PlayerStatePacket(entityId, clientTick, position, velocity, yaw, pitch, flags);
        }
        return true;
    }

    public static bool TryReadPlayerDespawn(byte[] data, out uint entityId)
    {
        entityId = 0;
        if (data == null || data.Length != BinaryHeaderSize + PlayerDespawnPayloadSize)
            return false;

        entityId = ReadUInt32(data, BinaryHeaderSize);
        return true;
    }

    public static byte[] CreateBlockPositionPacket(BinaryOpcode opcode, uint sequence, BlockPosition position)
    {
        byte[] packet = CreateBinaryPacket(opcode, sequence, BlockPositionPayloadSize);
        WriteInt32(packet, BinaryHeaderSize, position.X);
        WriteInt32(packet, BinaryHeaderSize + 4, position.Y);
        WriteInt32(packet, BinaryHeaderSize + 8, position.Z);
        return packet;
    }

    public static byte[] CreateChunkRequest(uint sequence, int chunkX, int chunkZ, uint generation)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.ChunkRequest, sequence, ChunkRequestPayloadSize);
        WriteInt32(packet, BinaryHeaderSize, chunkX);
        WriteInt32(packet, BinaryHeaderSize + 4, chunkZ);
        WriteUInt32(packet, BinaryHeaderSize + 8, generation);
        return packet;
    }

    public static byte[] CreateChunkRelease(uint sequence, int chunkX, int chunkZ, uint generation)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.ChunkRelease, sequence, ChunkRequestPayloadSize);
        WriteInt32(packet, BinaryHeaderSize, chunkX);
        WriteInt32(packet, BinaryHeaderSize + 4, chunkZ);
        WriteUInt32(packet, BinaryHeaderSize + 8, generation);
        return packet;
    }

    public static byte[] CreateSelectHotbarSlot(uint sequence, byte slot)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.SelectHotbarSlot, sequence, 1);
        packet[BinaryHeaderSize] = slot;
        return packet;
    }

    public static byte[] CreateContainerMove(uint sequence, ContainerMoveCommand command)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.ContainerMove, sequence, ContainerMovePayloadSize);
        WriteContainerSlot(packet, BinaryHeaderSize, command.Source);
        WriteContainerSlot(packet, BinaryHeaderSize + 7, command.Destination);
        WriteUInt16(packet, BinaryHeaderSize + 14, command.Count);
        WriteUInt32(packet, BinaryHeaderSize + 16, command.SourceRevision);
        WriteUInt32(packet, BinaryHeaderSize + 20, command.DestinationRevision);
        packet[BinaryHeaderSize + 24] = (byte)command.Operation;
        return packet;
    }

    public static string CreateCloseContainerJson(ContainerAddress address, uint requestId)
    {
        return "{\"v\":1,\"type\":\"close_container\",\"requestId\":" + requestId +
               ",\"payload\":{\"kind\":" + (byte)address.Kind + ",\"id\":" + address.Id + "}}";
    }

    public static string CreateAdJson(string type, string id, string placementId, string result, uint requestId) =>
        JsonUtility.ToJson(new JsonAdMessage
        {
            type = type, requestId = requestId,
            payload = new JsonAdPayload { id = id, placementId = placementId, result = result }
        });

    public static string CreateUiOpenedJson(string windowId, string openId, uint requestId) =>
        JsonUtility.ToJson(new JsonUiOpenedMessage
        {
            requestId = requestId,
            payload = new JsonUiOpenedPayload { windowId = windowId, openId = openId }
        });

    public static string CreateGameplayReadyJson(uint requestId) =>
        "{\"v\":1,\"type\":\"gameplay_ready\",\"requestId\":" + requestId + ",\"payload\":{}}";

    public static string CreateOpenBlockContainerJson(BlockPosition position, uint requestId) =>
        "{\"v\":1,\"type\":\"open_container\",\"requestId\":" + requestId +
        ",\"payload\":{\"x\":" + position.X + ",\"y\":" + position.Y + ",\"z\":" + position.Z + "}}";

    public static string CreateUseDoorJson(BlockPosition position, uint requestId) =>
        "{\"v\":1,\"type\":\"use_door\",\"requestId\":" + requestId +
        ",\"payload\":{\"x\":" + position.X + ",\"y\":" + position.Y + ",\"z\":" + position.Z + "}}";

    public static bool TryReadContainerSlotChanged(byte[] data, out ContainerSlotChangedPacket change)
    {
        change = default;
        if (data == null || data.Length < BinaryHeaderSize + ContainerSlotChangedBasePayloadSize)
            return false;
        try
        {
            uint rawComponentLength = ReadUInt32(data, BinaryHeaderSize + 15);
            if (rawComponentLength > ItemTagCodec.MaximumEncodedBytes) return false;
            int componentLength = (int)rawComponentLength;
            if (data.Length != BinaryHeaderSize + ContainerSlotChangedBasePayloadSize + componentLength) return false;
            change = new ContainerSlotChangedPacket(
                new ContainerAddress((ContainerKind)data[BinaryHeaderSize], ReadUInt32(data, BinaryHeaderSize + 1)),
                ReadUInt32(data, BinaryHeaderSize + 5),
                ReadUInt16(data, BinaryHeaderSize + 9),
                ReadUInt16(data, BinaryHeaderSize + 11),
                ReadUInt16(data, BinaryHeaderSize + 13),
                ItemTagCodec.Decode(data, BinaryHeaderSize + 19, componentLength));
            return true;
        }
        catch { return false; }
    }

    public static bool TryReadContainerSnapshot(byte[] data, out ContainerSnapshotPacket snapshot)
    {
        snapshot = default;
        if (data == null || data.Length < BinaryHeaderSize + 12) return false;
        int offset = BinaryHeaderSize;
        var address = new ContainerAddress((ContainerKind)data[offset], ReadUInt32(data, offset + 1));
        uint revision = ReadUInt32(data, offset + 5);
        byte selected = data[offset + 9];
        int slotCount = ReadUInt16(data, offset + 10);
        if (slotCount > 4096) return false;
        offset += 12;
        var slots = new InventoryItem[slotCount];
        try
        {
            for (int slot = 0; slot < slotCount; slot++)
            {
                if (offset + 8 > data.Length) return false;
                ushort itemId = ReadUInt16(data, offset);
                ushort count = ReadUInt16(data, offset + 2);
                uint rawComponentLength = ReadUInt32(data, offset + 4);
                if (rawComponentLength > ItemTagCodec.MaximumEncodedBytes) return false;
                int componentLength = (int)rawComponentLength;
                offset += 8;
                if (componentLength < 0 || offset + componentLength > data.Length) return false;
                ItemComponents components = ItemTagCodec.Decode(data, offset, componentLength);
                offset += componentLength;
                if (itemId != 0 && count != 0)
                    slots[slot] = new InventoryItem { Item = (Items)itemId, Count = count, Components = components };
            }
        }
        catch { return false; }
        if (offset != data.Length) return false;
        snapshot = new ContainerSnapshotPacket(address, revision, selected, slots);
        return true;
    }

    private static void WriteContainerSlot(byte[] packet, int offset, ContainerSlotAddress address)
    {
        packet[offset] = (byte)address.Container.Kind;
        WriteUInt32(packet, offset + 1, address.Container.Id);
        WriteUInt16(packet, offset + 5, (ushort)address.Slot);
    }

    public static bool TryReadChunkSnapshot(byte[] data, out ChunkSnapshotPacket snapshot)
    {
        snapshot = default;
        if (data == null || data.Length < BinaryHeaderSize + ChunkSnapshotHeaderSize)
            return false;

        int offset = BinaryHeaderSize;
        int chunkX = ReadInt32(data, offset);
        int chunkZ = ReadInt32(data, offset + 4);
        uint revision = ReadUInt32(data, offset + 8);
        uint generation = ReadUInt32(data, offset + 12);
        uint count = ReadUInt32(data, offset + 16);
        if (data[3] != 1 || count > 32768 ||
            data.Length != BinaryHeaderSize + ChunkSnapshotHeaderSize + count * 4)
            return false;

        offset += ChunkSnapshotHeaderSize;
        var fullChunk = new ushort[VoxelData.ChunkWidth * VoxelData.ChunkHeight * VoxelData.ChunkWidth];
        int flatIndex = 0;
        for (int run = 0; run < count; run++)
        {
            int runLength = ReadUInt16(data, offset);
            ushort voxel = ReadUInt16(data, offset + 2);
            offset += 4;
            if (runLength <= 0 || flatIndex + runLength > fullChunk.Length)
                return false;
            for (int n = 0; n < runLength; n++)
                fullChunk[flatIndex++] = voxel;
        }
        if (flatIndex != fullChunk.Length)
            return false;
        snapshot = new ChunkSnapshotPacket(chunkX, chunkZ, revision, generation, fullChunk);
        return true;
    }

    public static bool TryReadBlockChanged(byte[] data, out BlockChangedPacket change)
    {
        change = default;
        if (data == null || data.Length != BinaryHeaderSize + BlockChangedPayloadSize)
            return false;

        int offset = BinaryHeaderSize;
        var position = new BlockPosition(
            ReadInt32(data, offset),
            ReadInt32(data, offset + 4),
            ReadInt32(data, offset + 8));
        ushort voxel = ReadUInt16(data, offset + 12);
        change = new BlockChangedPacket(position, voxel);
        return true;
    }

    public static bool TryReadBlockChangedBatch(byte[] data, out BlockChangedPacket[] changes)
    {
        changes = null;
        if (data == null || data.Length < BinaryHeaderSize + 2)
            return false;

        int count = ReadUInt16(data, BinaryHeaderSize);
        if (data.Length != BinaryHeaderSize + 2 + count * BlockChangedPayloadSize)
            return false;

        changes = new BlockChangedPacket[count];
        int offset = BinaryHeaderSize + 2;
        for (int i = 0; i < count; i++, offset += BlockChangedPayloadSize)
        {
            var position = new BlockPosition(
                ReadInt32(data, offset),
                ReadInt32(data, offset + 4),
                ReadInt32(data, offset + 8));
            changes[i] = new BlockChangedPacket(position, ReadUInt16(data, offset + 12));
        }
        return true;
    }

    public static byte[] CreateBlockChangePacket(
        BinaryOpcode opcode,
        uint sequence,
        BlockPosition position,
        ushort voxel)
    {
        byte[] packet = CreateBinaryPacket(opcode, sequence, BlockChangedPayloadSize);
        WriteInt32(packet, BinaryHeaderSize, position.X);
        WriteInt32(packet, BinaryHeaderSize + 4, position.Y);
        WriteInt32(packet, BinaryHeaderSize + 8, position.Z);
        WriteUInt16(packet, BinaryHeaderSize + 12, voxel);
        return packet;
    }

    public static byte[] CreateAttackEntity(uint sequence, uint entityId)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.AttackEntity, sequence, 4);
        WriteUInt32(packet, BinaryHeaderSize, entityId);
        return packet;
    }

    public static byte[] CreateFoodUse(BinaryOpcode opcode, uint sequence, ushort itemId = 0)
    {
        int payloadLength = opcode == BinaryOpcode.CancelEating ? 0 : 2;
        byte[] packet = CreateBinaryPacket(opcode, sequence, payloadLength);
        if (payloadLength != 0) WriteUInt16(packet, BinaryHeaderSize, itemId);
        return packet;
    }

    public static byte[] CreateDropSelectedItem(uint sequence, bool dropAll)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.DropSelectedItem, sequence, 1);
        packet[BinaryHeaderSize] = dropAll ? (byte)1 : (byte)0;
        return packet;
    }

    public static byte[] CreateUseDynamite(uint sequence, BlockPosition position)
    {
        byte[] packet = CreateBinaryPacket(BinaryOpcode.UseDynamite, sequence, 12);
        WriteInt32(packet, BinaryHeaderSize, position.X);
        WriteInt32(packet, BinaryHeaderSize + 4, position.Y);
        WriteInt32(packet, BinaryHeaderSize + 8, position.Z);
        return packet;
    }

    public static bool TryReadEntityDamaged(byte[] data, out EntityDamagedPacket value)
    {
        value = default;
        if (data == null || data.Length != BinaryHeaderSize + 23) return false;
        value = new EntityDamagedPacket(ReadUInt32(data, BinaryHeaderSize), ReadUInt32(data, BinaryHeaderSize + 4),
            data[BinaryHeaderSize + 8], ReadUInt16(data, BinaryHeaderSize + 9), new Vector3(
                ReadFloat(data, BinaryHeaderSize + 11), ReadFloat(data, BinaryHeaderSize + 15), ReadFloat(data, BinaryHeaderSize + 19)));
        return true;
    }

    public static bool TryReadEntityRespawned(byte[] data, out EntityRespawnedPacket value)
    {
        value = default; if (data == null || data.Length != BinaryHeaderSize + 18) return false;
        value = new EntityRespawnedPacket(ReadUInt32(data, BinaryHeaderSize), new Vector3(
            ReadFloat(data, BinaryHeaderSize + 4), ReadFloat(data, BinaryHeaderSize + 8), ReadFloat(data, BinaryHeaderSize + 12)),
            ReadUInt16(data, BinaryHeaderSize + 16)); return true;
    }

    public static bool TryReadEntityHealth(byte[] data, out EntityHealthPacket value)
    {
        value = default;
        if (data == null || data.Length != BinaryHeaderSize + 6) return false;
        value = new EntityHealthPacket(ReadUInt32(data, BinaryHeaderSize), ReadUInt16(data, BinaryHeaderSize + 4));
        return true;
    }

    public static bool TryReadSaturationState(byte[] data, out SaturationStatePacket value)
    {
        value = default;
        if (data == null || data.Length != BinaryHeaderSize + 8) return false;
        float current = ReadFloat(data, BinaryHeaderSize);
        float maximum = ReadFloat(data, BinaryHeaderSize + 4);
        if (float.IsNaN(current) || float.IsInfinity(current) || maximum <= 0f) return false;
        value = new SaturationStatePacket(current, maximum);
        return true;
    }

    public static bool TryReadAuthoritativePosition(byte[] data, out AuthoritativePositionPacket value)
    {
        value = default;
        if (data == null || data.Length != BinaryHeaderSize + AuthoritativePositionPayloadSize) return false;
        uint entityId = ReadUInt32(data, BinaryHeaderSize);
        var position = new Vector3(ReadFloat(data, BinaryHeaderSize + 4), ReadFloat(data, BinaryHeaderSize + 8),
            ReadFloat(data, BinaryHeaderSize + 12));
        if (!IsFinite(position)) return false;
        value = new AuthoritativePositionPacket(entityId, position);
        return true;
    }

    public static bool TryReadEntityEquipment(byte[] data, out EntityEquipmentPacket value)
    {
        value = default;
        if (data == null || (data.Length != BinaryHeaderSize + 14 && data.Length != BinaryHeaderSize + 15)) return false;
        var itemIds = new ushort[4];
        for (int slot = 0; slot < itemIds.Length; slot++)
            itemIds[slot] = ReadUInt16(data, BinaryHeaderSize + 4 + slot * 2);
        value = new EntityEquipmentPacket(ReadUInt32(data, BinaryHeaderSize), itemIds,
            ReadUInt16(data, BinaryHeaderSize + 12), data.Length == BinaryHeaderSize + 15 ?
                (byte)(data[BinaryHeaderSize + 14] & 0x1f) : (byte)0);
        return true;
    }

    public static bool TryReadDropSpawned(byte[] data, out DropEntityPacket value)
    {
        value = default;
        if (data == null || (data.Length != BinaryHeaderSize + 20 && data.Length != BinaryHeaderSize + 33)) return false;
        bool motion = data.Length == BinaryHeaderSize + 33;
        value = new DropEntityPacket(ReadUInt32(data, BinaryHeaderSize), ReadUInt16(data, BinaryHeaderSize + 4),
            ReadUInt16(data, BinaryHeaderSize + 6), new Vector3(ReadFloat(data, BinaryHeaderSize + 8),
                ReadFloat(data, BinaryHeaderSize + 12), ReadFloat(data, BinaryHeaderSize + 16)),
            motion ? new Vector3(ReadFloat(data, BinaryHeaderSize + 20), ReadFloat(data, BinaryHeaderSize + 24),
                ReadFloat(data, BinaryHeaderSize + 28)) : Vector3.zero,
            motion && data[BinaryHeaderSize + 32] != 0, motion);
        return true;
    }

    public static bool TryReadDropMotionBatch(byte[] data, out DropMotionPacket[] values)
    {
        values = null;
        if (data == null || data.Length < BinaryHeaderSize + 2) return false;
        int count = ReadUInt16(data, BinaryHeaderSize);
        if (count > 64 || data.Length != BinaryHeaderSize + 2 + count * 29) return false;
        values = new DropMotionPacket[count];
        for (int i = 0; i < count; i++)
        {
            int at = BinaryHeaderSize + 2 + i * 29;
            var position = new Vector3(ReadFloat(data, at + 4), ReadFloat(data, at + 8), ReadFloat(data, at + 12));
            var velocity = new Vector3(ReadFloat(data, at + 16), ReadFloat(data, at + 20), ReadFloat(data, at + 24));
            if (!IsFinite(position) || !IsFinite(velocity)) return false;
            values[i] = new DropMotionPacket(ReadUInt32(data, at), position, velocity, data[at + 28] != 0);
        }
        return true;
    }

    public static bool TryReadDropChangeBatch(byte[] data, out DropChangePacket[] values)
    {
        values = null;
        if (data == null || data.Length < BinaryHeaderSize + 2) return false;
        int count = ReadUInt16(data, BinaryHeaderSize);
        if (count > 64) return false;
        var parsed = new DropChangePacket[count];
        int at = BinaryHeaderSize + 2;
        for (int i = 0; i < count; i++)
        {
            if (data.Length - at < 5) return false;
            byte kind = data[at++];
            uint id = ReadUInt32(data, at); at += 4;
            if (kind == 0) { parsed[i] = new DropChangePacket(id); continue; }
            if (kind != 1 || data.Length - at < 29) return false;
            ushort itemId = ReadUInt16(data, at); at += 2;
            ushort stackCount = ReadUInt16(data, at); at += 2;
            var position = new Vector3(ReadFloat(data, at), ReadFloat(data, at + 4), ReadFloat(data, at + 8)); at += 12;
            var velocity = new Vector3(ReadFloat(data, at), ReadFloat(data, at + 4), ReadFloat(data, at + 8)); at += 12;
            bool resting = data[at++] != 0;
            if (!IsFinite(position) || !IsFinite(velocity)) return false;
            parsed[i] = new DropChangePacket(new DropEntityPacket(id, itemId, stackCount, position, velocity, resting, true));
        }
        if (at != data.Length) return false;
        values = parsed;
        return true;
    }

    public static bool TryReadDropDespawned(byte[] data, out uint id)
    {
        id = 0;
        if (data == null || data.Length != BinaryHeaderSize + 4) return false;
        id = ReadUInt32(data, BinaryHeaderSize); return true;
    }

    public static bool TryReadDropPickedUp(byte[] data, out DropPickupPacket value)
    {
        value = default;
        if (data == null || data.Length != BinaryHeaderSize + 16) return false;
        var position = new Vector3(ReadFloat(data, BinaryHeaderSize + 4),
            ReadFloat(data, BinaryHeaderSize + 8), ReadFloat(data, BinaryHeaderSize + 12));
        if (!IsFinite(position)) return false;
        value = new DropPickupPacket(ReadUInt32(data, BinaryHeaderSize), position);
        return true;
    }

    public static bool TryReadHeader(byte[] data, out BinaryPacketHeader header)
    {
        header = default;
        if (data == null || data.Length < BinaryHeaderSize || data[0] != BinaryMagic)
            return false;

        header = new BinaryPacketHeader(
            data[1],
            (BinaryOpcode)data[2],
            data[3],
            ReadUInt32(data, 4));
        return true;
    }

    public static bool TryReadPingTime(byte[] data, out double clientTimeMilliseconds)
    {
        clientTimeMilliseconds = 0;
        if (data == null || data.Length < BinaryHeaderSize + sizeof(double))
            return false;

        clientTimeMilliseconds = ReadDouble(data, BinaryHeaderSize);
        return true;
    }

    private static byte[] CreateBinaryPacket(BinaryOpcode opcode, uint sequence, int payloadLength)
    {
        byte[] packet = new byte[BinaryHeaderSize + payloadLength];
        packet[0] = BinaryMagic;
        packet[1] = Version;
        packet[2] = (byte)opcode;
        packet[3] = 0;
        WriteUInt32(packet, 4, sequence);
        return packet;
    }

    private static void WriteUInt32(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)value;
        target[offset + 1] = (byte)(value >> 8);
        target[offset + 2] = (byte)(value >> 16);
        target[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteInt32(byte[] target, int offset, int value)
    {
        WriteUInt32(target, offset, unchecked((uint)value));
    }

    private static int ReadInt32(byte[] source, int offset)
    {
        return unchecked((int)ReadUInt32(source, offset));
    }

    private static ushort ReadUInt16(byte[] source, int offset)
    {
        return (ushort)(source[offset] | (source[offset + 1] << 8));
    }

    private static void WriteUInt16(byte[] target, int offset, ushort value)
    {
        target[offset] = (byte)value;
        target[offset + 1] = (byte)(value >> 8);
    }

    private static uint ReadUInt32(byte[] source, int offset)
    {
        return
            source[offset] |
            ((uint)source[offset + 1] << 8) |
            ((uint)source[offset + 2] << 16) |
            ((uint)source[offset + 3] << 24);
    }

    private static void WriteDouble(byte[] target, int offset, double value)
    {
        WriteUInt64(target, offset, unchecked((ulong)BitConverter.DoubleToInt64Bits(value)));
    }

    private static void WriteFloat(byte[] target, int offset, float value)
    {
        WriteUInt32(target, offset, unchecked((uint)BitConverter.SingleToInt32Bits(value)));
    }

    private static float ReadFloat(byte[] source, int offset)
    {
        return BitConverter.Int32BitsToSingle(unchecked((int)ReadUInt32(source, offset)));
    }

    private static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static double ReadDouble(byte[] source, int offset)
    {
        return BitConverter.Int64BitsToDouble(unchecked((long)ReadUInt64(source, offset)));
    }

    private static void WriteUInt64(byte[] target, int offset, ulong value)
    {
        WriteUInt32(target, offset, (uint)value);
        WriteUInt32(target, offset + 4, (uint)(value >> 32));
    }

    private static ulong ReadUInt64(byte[] source, int offset)
    {
        return ReadUInt32(source, offset) | ((ulong)ReadUInt32(source, offset + 4) << 32);
    }
}
