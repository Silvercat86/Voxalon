using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class OnlineGameSession : IGameSession, IChunkSource, IInventorySession, ICraftingStationAvailability,
    IFurnaceStateSource, IDynamiteActions, IDoorActions, IServerUiSession
{
    private readonly struct ChunkRequestState
    {
        public readonly uint Generation;
        public readonly float SentAt;

        public ChunkRequestState(uint generation, float sentAt)
        {
            Generation = generation;
            SentAt = sentAt;
        }
    }

    private readonly struct PendingBreak
    {
        public readonly BlockPosition Position;
        public readonly ushort OriginalVoxel;
        public readonly Chunk Chunk;

        public PendingBreak(BlockPosition position, ushort originalVoxel, Chunk chunk)
        {
            Position = position;
            OriginalVoxel = originalVoxel;
            Chunk = chunk;
        }
    }

    private readonly NetworkManager network;
    private readonly World world;
    private readonly PlatformServices platformServices;
    private BlockPosition activePosition;
    private bool hasActiveBreak;
    private readonly Dictionary<uint, PendingBreak> pendingBreaks = new Dictionary<uint, PendingBreak>();
    private readonly Dictionary<BlockPosition, uint> pendingBreakPositions = new Dictionary<BlockPosition, uint>();
    private readonly Dictionary<long, ChunkSnapshotPacket> pendingSnapshots = new Dictionary<long, ChunkSnapshotPacket>();
    private readonly Dictionary<long, ChunkRequestState> requestedChunks = new Dictionary<long, ChunkRequestState>();
    private readonly ChunkRequestLedger chunkRequests = new ChunkRequestLedger();
    private readonly Dictionary<uint, uint> furnaceRevisions = new Dictionary<uint, uint>();
    private readonly ItemContainerModel playerInventory;
    private readonly ItemContainerModel playerEquipment;
    private readonly Dictionary<ContainerAddress, ItemContainerModel> authoritativeContainers =
        new Dictionary<ContainerAddress, ItemContainerModel>();
    private readonly List<ContainerMoveCommand> pendingMoves = new List<ContainerMoveCommand>();
    private uint activeMoveRequestId;
    private int selectedSlot;
    private float saturation = 20f;
    private float maximumSaturation = 20f;
    private readonly List<ServerUiWindow> serverUiWindows = new List<ServerUiWindow>();
    private readonly Dictionary<string, ServerUiWindow> serverUiById = new Dictionary<string, ServerUiWindow>(StringComparer.Ordinal);
    private readonly List<ServerUiEntryPoint> serverUiEntryPoints = new List<ServerUiEntryPoint>();
    private readonly List<ServerUiBuiltInButton> serverUiBuiltInButtons = new List<ServerUiBuiltInButton>();
    private readonly List<ServerUiHudWidget> serverUiHudWidgets = new List<ServerUiHudWidget>();
    private uint serverUiRevision;
    private bool waitingForUiResync;
    private long coins;

    public event Action<BlockChangedEvent> BlockChanged;
    public event Action<int, InventorySlotState> SlotChanged;
    public event Action<int> SelectedSlotChanged;
    public event Action<EntityStateEvent> EntityStateChanged;
    public event Action<uint> EntityRemoved;
    public event Action<EntityDamagedEvent> EntityDamaged;
    public event Action<EntityRespawnedEvent> EntityRespawned;
    public event Action<EntityPositionCorrectionEvent> EntityPositionCorrected;
    public event Action<EntityEquipmentEvent> EntityEquipmentChanged;
    public event Action<EntityHealthEvent> EntityHealthChanged;
    public event Action<SessionActionRejectedEvent> ActionRejected;
    public event Action<ContainerAddress> ContainerOpened;
    public event Action<ContainerAddress> ContainerClosed;
    public event Action<DropEntityEvent> DropSpawned;
    public event Action<uint> DropRemoved;
    public event Action<DropMotionEvent> DropMotionChanged;
    public event Action<DropPickupEvent> DropPickedUp;
    public event Action<FurnaceStateEvent> FurnaceStateChanged;
    public event Action<SaturationChangedEvent> SaturationChanged;
    public event Action ServerUiChanged;
    public event Action<string> ServerUiNavigationRequested;
    public uint LocalEntityId => network.LocalEntityId;
    public IInventorySession Inventory => this;
    public ContainerCollection Containers { get; } = new ContainerCollection();
    public int SlotCount => playerInventory.SlotCount;
    public int SelectedSlot => selectedSlot;
    public bool IsServerAuthoritative => true;
    public bool IsReady => network.IsSessionReady;
    public float Saturation => saturation;
    public float MaximumSaturation => maximumSaturation;
    public IReadOnlyList<ServerUiWindow> ServerUiWindows => serverUiWindows;
    public long Coins => coins;
    public IReadOnlyList<ServerUiEntryPoint> ServerUiEntryPoints => serverUiEntryPoints;
    public IReadOnlyList<ServerUiBuiltInButton> ServerUiBuiltInButtons => serverUiBuiltInButtons;
    public IReadOnlyList<ServerUiHudWidget> ServerUiHudWidgets => serverUiHudWidgets;

    public OnlineGameSession(NetworkManager network, World world, PlatformServices platformServices)
    {
        this.network = network ?? throw new ArgumentNullException(nameof(network));
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.platformServices = platformServices ?? throw new ArgumentNullException(nameof(platformServices));
        playerInventory = Containers.Open(ContainerAddress.PlayerInventory, PlayerInventoryLayout.TotalSlotCount, true);
        playerEquipment = Containers.Open(new ContainerAddress(ContainerKind.PlayerEquipment, 0), 4, true);
        authoritativeContainers.Add(playerInventory.Address,
            new ItemContainerModel(playerInventory.Address, playerInventory.SlotCount, true));
        authoritativeContainers.Add(playerEquipment.Address,
            new ItemContainerModel(playerEquipment.Address, playerEquipment.SlotCount, true));
        network.BlockChangedReceived += OnBlockChanged;
        network.ChunkSnapshotReceived += OnChunkSnapshot;
        network.InventorySnapshotReceived += OnInventorySnapshot;
        network.ContainerSlotChangedReceived += OnContainerSlotChanged;
        network.ContainerSnapshotReceived += OnContainerSnapshot;
        network.ContainerClosedReceived += OnContainerClosed;
        network.FurnaceStateReceived += OnFurnaceState;
        network.ConnectionStateChanged += OnConnectionStateChanged;
        network.SessionInterrupted += OnSessionInterrupted;
        network.PlayerStateReceived += OnPlayerState;
        network.PlayerDespawnReceived += OnPlayerDespawn;
        network.ServerErrorReceived += OnServerError;
        network.ContainerMoveAppliedReceived += OnContainerMoveApplied;
        network.ContainerMoveSendFailed += OnContainerMoveSendFailed;
        network.ServerUiManifestReceived += OnServerUiPayload;
        network.ServerUiStateReceived += OnServerUiPayload;
        network.ServerUiPatchReceived += OnServerUiPatch;
        network.EntityDamagedReceived += OnEntityDamaged;
        network.EntityRespawnedReceived += OnEntityRespawned;
        network.AuthoritativePositionReceived += OnAuthoritativePosition;
        network.EntityEquipmentReceived += OnEntityEquipment;
        network.EntityHealthReceived += OnEntityHealth;
        network.SaturationStateReceived += OnSaturationState;
        network.DropSpawnedReceived += OnDropSpawned;
        network.DropDespawnedReceived += OnDropRemoved;
        network.DropMotionReceived += OnDropMotion;
        network.DropPickedUpReceived += OnDropPickedUp;
    }

    public SessionActionResult StartBreaking(StartBreakingCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        activePosition = command.Position;
        hasActiveBreak = true;
        network.SendStartBreaking(command.Position);
        return SessionActionResult.Pending();
    }

    public SessionActionResult CancelBreaking()
    {
        if (!hasActiveBreak)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);

        network.SendCancelBreaking(activePosition);
        hasActiveBreak = false;
        return SessionActionResult.Pending();
    }

    public SessionActionResult CompleteBreaking(CompleteBreakingCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        if (!hasActiveBreak || !activePosition.Equals(command.Position))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);

        uint requestId = network.SendCompleteBreaking(command.Position);
        if (requestId == 0) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        hasActiveBreak = false;
        Vector3Int position = command.Position.ToVector3Int();
        Chunk chunk = world.GetChunkFromVector3(position);
        if (chunk != null && chunk.IsVoxelMapPopulated && pendingBreaks.Count < 64 &&
            !pendingBreakPositions.ContainsKey(command.Position))
        {
            ushort original = chunk.GetVoxel(position);
            if (original != 0)
            {
                pendingBreaks.Add(requestId, new PendingBreak(command.Position, original, chunk));
                pendingBreakPositions.Add(command.Position, requestId);
                chunk.EditVoxelWithState(position, Items.Empty, 0);
            }
        }
        return SessionActionResult.Pending();
    }

    public SessionActionResult PlaceBlock(PlaceBlockCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendPlaceBlock(command.Position, command.Voxel);
        return SessionActionResult.Pending();
    }

    public SessionActionResult UseDynamite(BlockPosition position)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendUseDynamite(position);
        return SessionActionResult.Pending();
    }

    public SessionActionResult UseDoor(BlockPosition position)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendUseDoor(position);
        return SessionActionResult.Pending();
    }

    public bool TryGetServerUiWindow(string windowId, out ServerUiWindow window) =>
        serverUiById.TryGetValue(windowId ?? string.Empty, out window);

    public SessionActionResult InvokeServerUiAction(string windowId, uint revision, string actionId, string selection)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        if (string.IsNullOrWhiteSpace(windowId) || string.IsNullOrWhiteSpace(actionId) ||
            !serverUiById.TryGetValue(windowId, out ServerUiWindow window) || window.Revision != revision)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (window.Template == "primitive_canvas")
        {
            foreach (ServerUiPrimitive primitive in window.ModalPrimitives.Count > 0 ? window.ModalPrimitives : window.Primitives)
            {
                if (primitive.Kind == "input" && primitive.ChangeActionId == actionId &&
                    selection != null && selection.Length <= primitive.MaxLength)
                {
                    network.SendServerUiAction(windowId, revision, actionId, selection);
                    return SessionActionResult.Pending();
                }
                if (!PrimitiveHasAction(primitive.Kind) || primitive.Behavior != "server" ||
                    primitive.ActionId != actionId || !primitive.Enabled) continue;
                bool inputAction = !string.IsNullOrEmpty(primitive.InputId);
                if ((!inputAction && !ValidPrimitiveSelection(primitive, selection)) ||
                    (inputAction && (selection == null || selection.Length > 80)))
                    return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
                network.SendServerUiAction(windowId, revision, actionId, selection);
                return SessionActionResult.Pending();
            }
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        }
        ServerUiItem selectedItem = null;
        foreach (ServerUiItem item in window.Items)
            if (string.Equals(item.Key, selection, StringComparison.Ordinal)) { selectedItem = item; break; }
        if (selectedItem == null) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        ServerUiAction selectedAction = null;
        foreach (ServerUiAction action in selectedItem.Actions)
            if (string.Equals(action.Id, actionId, StringComparison.Ordinal)) { selectedAction = action; break; }
        if (selectedAction == null || !selectedAction.Enabled)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (selectedAction.Behavior == "platform_purchase")
        {
            if (!ProductSettings.RealMoneyPurchasesEnabled)
                return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
            PlatformPurchaseResult result = platformServices.RequestPurchase(selectedAction.Argument);
            return result == PlatformPurchaseResult.Requested
                ? SessionActionResult.Pending()
                : SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        }
        if (selectedAction.Behavior != "server")
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        network.SendServerUiAction(windowId, revision, actionId, selection);
        return SessionActionResult.Pending();
    }

    private static bool PrimitiveHasAction(string kind) =>
        kind == "button" || kind == "tabs" || kind == "toggle" || kind == "slider" ||
        kind == "stepper" || kind == "dropdown";

    private static bool ValidPrimitiveSelection(ServerUiPrimitive primitive, string selection)
    {
        if (primitive.Kind == "toggle") return selection == (primitive.Value > 0f ? "false" : "true");
        if (primitive.Kind == "tabs" || primitive.Kind == "dropdown")
            return Array.IndexOf(primitive.Options, selection) >= 0;
        if (primitive.Kind == "slider" || primitive.Kind == "stepper")
        {
            if (!float.TryParse(selection, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float value) ||
                value < primitive.Min || value > primitive.Max || primitive.Step <= 0f) return false;
            float steps = (value - primitive.Min) / primitive.Step;
            return Mathf.Abs(steps - Mathf.Round(steps)) < .001f &&
                (primitive.Kind != "stepper" || Mathf.Abs(value - primitive.Value) <= primitive.Step + .001f);
        }
        return selection == primitive.Selection;
    }

    public void Dispose()
    {
        RollbackAllPendingBreaks();
        network.EndSession();
        network.BlockChangedReceived -= OnBlockChanged;
        network.ChunkSnapshotReceived -= OnChunkSnapshot;
        network.InventorySnapshotReceived -= OnInventorySnapshot;
        network.ContainerSlotChangedReceived -= OnContainerSlotChanged;
        network.ContainerSnapshotReceived -= OnContainerSnapshot;
        network.ContainerClosedReceived -= OnContainerClosed;
        network.FurnaceStateReceived -= OnFurnaceState;
        network.ConnectionStateChanged -= OnConnectionStateChanged;
        network.SessionInterrupted -= OnSessionInterrupted;
        network.PlayerStateReceived -= OnPlayerState;
        network.PlayerDespawnReceived -= OnPlayerDespawn;
        network.ServerErrorReceived -= OnServerError;
        network.ContainerMoveAppliedReceived -= OnContainerMoveApplied;
        network.ContainerMoveSendFailed -= OnContainerMoveSendFailed;
        network.ServerUiManifestReceived -= OnServerUiPayload;
        network.ServerUiStateReceived -= OnServerUiPayload;
        network.ServerUiPatchReceived -= OnServerUiPatch;
        network.EntityDamagedReceived -= OnEntityDamaged;
        network.EntityRespawnedReceived -= OnEntityRespawned;
        network.AuthoritativePositionReceived -= OnAuthoritativePosition;
        network.EntityEquipmentReceived -= OnEntityEquipment;
        network.EntityHealthReceived -= OnEntityHealth;
        network.SaturationStateReceived -= OnSaturationState;
        network.DropSpawnedReceived -= OnDropSpawned;
        network.DropDespawnedReceived -= OnDropRemoved;
        network.DropMotionReceived -= OnDropMotion;
        network.DropPickedUpReceived -= OnDropPickedUp;
    }

    public SessionActionResult Start()
    {
        network.BeginSession();
        return SessionActionResult.Pending();
    }

    public SessionActionResult Disconnect()
    {
        network.EndSession();
        return SessionActionResult.Applied();
    }

    public SessionActionResult Reconnect()
    {
        network.EndSession();
        network.BeginSession();
        return SessionActionResult.Pending();
    }

    public SessionActionResult AttackEntity(AttackEntityCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendAttackEntity(command.EntityId);
        return SessionActionResult.Pending();
    }

    public SessionActionResult StartEating(StartEatingCommand command)
    {
        if (!IsReady || command.ItemId == 0) return SessionActionResult.Rejected(
            IsReady ? SessionRejectionReason.InvalidState : SessionRejectionReason.Disconnected);
        network.SendFoodUse(BinaryOpcode.StartEating, command.ItemId);
        return SessionActionResult.Pending();
    }

    public SessionActionResult CancelEating()
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendFoodUse(BinaryOpcode.CancelEating);
        return SessionActionResult.Pending();
    }

    public SessionActionResult CompleteEating(StartEatingCommand command)
    {
        if (!IsReady || command.ItemId == 0) return SessionActionResult.Rejected(
            IsReady ? SessionRejectionReason.InvalidState : SessionRejectionReason.Disconnected);
        network.SendFoodUse(BinaryOpcode.CompleteEating, command.ItemId);
        return SessionActionResult.Pending();
    }

    public SessionActionResult CraftItem(CraftItemCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        if (string.IsNullOrWhiteSpace(command.RecipeId) || command.Count == 0)
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        if (!CanUseCraftingStation(command.Station))
            return SessionActionResult.Rejected(SessionRejectionReason.OutOfRange);
        network.SendCraftItem(command.RecipeId, command.Count, command.Station);
        return SessionActionResult.Pending();
    }

    public bool CanUseCraftingStation(string station) => true;

    private void OnPlayerState(PlayerStatePacket state)
    {
        EntityStateChanged?.Invoke(new EntityStateEvent(state.EntityId, state.ClientTick,
            new Float3(state.Position.x, state.Position.y, state.Position.z),
            new Float3(state.Velocity.x, state.Velocity.y, state.Velocity.z),
            state.Yaw, state.Pitch, state.Flags));
    }

    private void OnPlayerDespawn(uint entityId) => EntityRemoved?.Invoke(entityId);
    private void OnEntityDamaged(EntityDamagedPacket packet) => EntityDamaged?.Invoke(
        new EntityDamagedEvent(packet.AttackerId, packet.TargetId, packet.Damage, packet.RemainingHealth,
            new Float3(packet.Knockback.x, packet.Knockback.y, packet.Knockback.z)));
    private void OnEntityRespawned(EntityRespawnedPacket packet) => EntityRespawned?.Invoke(
        new EntityRespawnedEvent(packet.EntityId, new Float3(packet.Position.x, packet.Position.y, packet.Position.z), packet.Health));
    private void OnAuthoritativePosition(AuthoritativePositionPacket packet) => EntityPositionCorrected?.Invoke(
        new EntityPositionCorrectionEvent(packet.EntityId, new Float3(packet.Position.x, packet.Position.y, packet.Position.z)));

    private void OnEntityEquipment(EntityEquipmentPacket packet) => EntityEquipmentChanged?.Invoke(
        new EntityEquipmentEvent(packet.EntityId, packet.ItemIds, packet.HeldItemId, packet.GlintFlags));
    private void OnEntityHealth(EntityHealthPacket packet) => EntityHealthChanged?.Invoke(
        new EntityHealthEvent(packet.EntityId, packet.Health));
    private void OnSaturationState(SaturationStatePacket packet)
    {
        saturation = Mathf.Clamp(packet.Current, 0f, packet.Maximum);
        maximumSaturation = packet.Maximum;
        SaturationChanged?.Invoke(new SaturationChangedEvent(saturation, maximumSaturation));
    }

    private void OnServerUiPayload(JsonWelcomePayload payload)
    {
        if (payload == null || payload.windows == null || payload.uiRevision < serverUiRevision)
        {
            Debug.LogWarning($"Server UI manifest ignored: payload={(payload != null)}, windows={payload?.windows?.Length ?? -1}, entries={payload?.entryPoints?.Length ?? -1}, revision={payload?.uiRevision ?? 0}, current={serverUiRevision}");
            return;
        }
        waitingForUiResync = false;
        Debug.Log($"Server UI manifest received: revision={payload.uiRevision}, windows={payload.windows.Length}, entries={payload.entryPoints?.Length ?? 0}");
        var nextWindows = new List<ServerUiWindow>(payload.windows.Length);
        var nextById = new Dictionary<string, ServerUiWindow>(StringComparer.Ordinal);
        foreach (JsonServerUiWindow source in payload.windows)
        {
            ServerUiWindow window = ConvertServerUiWindow(source, payload.uiRevision);
            if (window == null || nextById.ContainsKey(window.Id))
            {
                Debug.LogWarning($"Server UI rejected window '{source?.id ?? "<null>"}' (template='{source?.template ?? "<null>"}', itemCount={source?.items?.Length ?? -1}, primitiveCount={source?.primitives?.Length ?? -1}, titleStyleNull={source?.titleStyle == null}, closeStyleNull={source?.closeStyle == null})");
                continue;
            }
            nextWindows.Add(window);
            nextById.Add(window.Id, window);
        }
        serverUiRevision = payload.uiRevision;
        coins = Math.Max(0L, payload.coins);
        serverUiWindows.Clear();
        serverUiWindows.AddRange(nextWindows);
        serverUiById.Clear();
        foreach (KeyValuePair<string, ServerUiWindow> pair in nextById) serverUiById.Add(pair.Key, pair.Value);
        serverUiEntryPoints.Clear();
        var entryPointIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonServerUiEntryPoint source in payload.entryPoints ?? Array.Empty<JsonServerUiEntryPoint>())
        {
            ServerUiEntryPoint entryPoint = ConvertServerUiEntryPoint(source, nextById);
            if (entryPoint != null && entryPointIds.Add(entryPoint.Id)) serverUiEntryPoints.Add(entryPoint);
        }
        serverUiBuiltInButtons.Clear();
        foreach (JsonServerUiBuiltInButton source in payload.builtInButtons ?? Array.Empty<JsonServerUiBuiltInButton>())
        {
            ServerUiBuiltInButton button = ConvertBuiltInButton(source);
            if (button != null && !serverUiBuiltInButtons.Exists(value => value.Id == button.Id))
                serverUiBuiltInButtons.Add(button);
        }
        serverUiHudWidgets.Clear();
        var hudWidgetIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonServerUiHudWidget source in payload.hudWidgets ?? Array.Empty<JsonServerUiHudWidget>())
        {
            ServerUiHudWidget widget = ConvertServerUiHudWidget(source, payload.uiRevision);
            if (widget != null && hudWidgetIds.Add(widget.Id)) serverUiHudWidgets.Add(widget);
        }
        Debug.Log($"Server UI applied: revision={serverUiRevision}, windows={serverUiWindows.Count}, entries={serverUiEntryPoints.Count}, coins={coins}");
        ServerUiChanged?.Invoke();
        if (!string.IsNullOrEmpty(payload.openWindowId) && nextById.ContainsKey(payload.openWindowId))
            ServerUiNavigationRequested?.Invoke(payload.openWindowId);
    }

    private void RequestUiResync()
    {
        if (waitingForUiResync) return;
        waitingForUiResync = true;
        network.RequestServerUiResync();
    }

    private static ServerUiPrimitive[] MergePrimitiveChanges(IReadOnlyList<ServerUiPrimitive> previous,
        JsonServerUiPrimitive[] changes, float width, float height)
    {
        if (changes == null) return null;
        var result = new ServerUiPrimitive[previous.Count];
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < previous.Count; index++)
        {
            result[index] = previous[index];
            indices.Add(previous[index].Id, index);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonServerUiPrimitive source in changes)
        {
            ServerUiPrimitive value = ConvertServerUiPrimitive(source);
            if (value == null || !indices.TryGetValue(value.Id, out int index) || !seen.Add(value.Id) ||
                (string.IsNullOrEmpty(value.Anchor) &&
                 (value.X + value.Width > width || value.Y + value.Height > height))) return null;
            result[index] = value;
        }
        return result;
    }

    private void OnServerUiPatch(JsonWelcomePayload payload)
    {
        if (payload == null || payload.uiRevision < serverUiRevision) return;
        if (waitingForUiResync) return;
        if (payload.baseRevision != serverUiRevision)
        {
            RequestUiResync();
            return;
        }
        var nextWindows = new List<ServerUiWindow>(serverUiWindows);
        var nextById = new Dictionary<string, ServerUiWindow>(serverUiById, StringComparer.Ordinal);
        var nextEntries = new List<ServerUiEntryPoint>(serverUiEntryPoints);
        var nextWidgets = new List<ServerUiHudWidget>(serverUiHudWidgets);
        bool windowsChanged = false, entriesChanged = false, widgetsChanged = false;
        bool builtInButtonsChanged = false;
        var seenWindows = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in payload.removedWindowIds ?? Array.Empty<string>())
        {
            if (!ValidIdentifier(id) || !seenWindows.Add(id) || !nextById.Remove(id))
            { RequestUiResync(); return; }
            nextWindows.RemoveAll(window => window.Id == id);
            windowsChanged = true;
        }
        foreach (JsonServerUiWindow source in payload.windows ?? Array.Empty<JsonServerUiWindow>())
        {
            ServerUiWindow window = ConvertServerUiWindow(source, payload.uiRevision);
            if (window == null || !seenWindows.Add(window.Id))
            { RequestUiResync(); return; }
            int index = nextWindows.FindIndex(value => value.Id == window.Id);
            if (index < 0) nextWindows.Add(window);
            else nextWindows[index] = window;
            nextById[window.Id] = window;
            windowsChanged = true;
        }
        foreach (JsonServerUiWindowPatch patch in payload.windowPatches ?? Array.Empty<JsonServerUiWindowPatch>())
        {
            if (patch == null || !ValidIdentifier(patch.id) || !seenWindows.Add(patch.id) ||
                !nextById.TryGetValue(patch.id, out ServerUiWindow oldWindow) ||
                oldWindow.Template != "primitive_canvas")
            { RequestUiResync(); return; }
            ServerUiPrimitive[] primitives = MergePrimitiveChanges(oldWindow.Primitives,
                patch.primitives, oldWindow.CanvasWidth, oldWindow.CanvasHeight);
            ServerUiPrimitive[] modalPrimitives = MergePrimitiveChanges(oldWindow.ModalPrimitives,
                patch.modalPrimitives, oldWindow.CanvasWidth, oldWindow.CanvasHeight);
            if (primitives == null || modalPrimitives == null)
            { RequestUiResync(); return; }
            ServerUiWindow window = oldWindow.WithPrimitives(payload.uiRevision, primitives, modalPrimitives);
            nextWindows[nextWindows.FindIndex(value => value.Id == patch.id)] = window;
            nextById[patch.id] = window;
            windowsChanged = true;
        }
        var seenEntries = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in payload.removedEntryPointIds ?? Array.Empty<string>())
        {
            if (!ValidIdentifier(id) || !seenEntries.Add(id) ||
                nextEntries.RemoveAll(entry => entry.Id == id) == 0)
            { RequestUiResync(); return; }
            entriesChanged = true;
        }
        foreach (JsonServerUiEntryPoint source in payload.entryPoints ?? Array.Empty<JsonServerUiEntryPoint>())
        {
            ServerUiEntryPoint entry = ConvertServerUiEntryPoint(source, nextById);
            if (entry == null || !seenEntries.Add(entry.Id))
            { RequestUiResync(); return; }
            int index = nextEntries.FindIndex(value => value.Id == entry.Id);
            if (index < 0) nextEntries.Add(entry);
            else nextEntries[index] = entry;
            entriesChanged = true;
        }
        if (nextEntries.Exists(entry => !nextById.ContainsKey(entry.TargetWindowId)))
        { RequestUiResync(); return; }
        if (payload.builtInButtons != null)
        {
            var nextBuiltIns = new List<ServerUiBuiltInButton>();
            foreach (JsonServerUiBuiltInButton source in payload.builtInButtons)
            {
                ServerUiBuiltInButton button = ConvertBuiltInButton(source);
                if (button == null || nextBuiltIns.Exists(value => value.Id == button.Id))
                { RequestUiResync(); return; }
                nextBuiltIns.Add(button);
            }
            serverUiBuiltInButtons.Clear();
            serverUiBuiltInButtons.AddRange(nextBuiltIns);
            builtInButtonsChanged = true;
        }
        var seenWidgets = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in payload.removedHudWidgetIds ?? Array.Empty<string>())
        {
            if (!ValidIdentifier(id) || !seenWidgets.Add(id) ||
                nextWidgets.RemoveAll(widget => widget.Id == id) == 0)
            { RequestUiResync(); return; }
            widgetsChanged = true;
        }
        foreach (JsonServerUiHudWidget source in payload.hudWidgets ?? Array.Empty<JsonServerUiHudWidget>())
        {
            ServerUiHudWidget widget = ConvertServerUiHudWidget(source, payload.uiRevision);
            if (widget == null || !seenWidgets.Add(widget.Id))
            { RequestUiResync(); return; }
            int index = nextWidgets.FindIndex(value => value.Id == widget.Id);
            if (index < 0) nextWidgets.Add(widget);
            else nextWidgets[index] = widget;
            widgetsChanged = true;
        }
        bool coinsChanged = coins != Math.Max(0L, payload.coins);
        serverUiRevision = payload.uiRevision;
        coins = Math.Max(0L, payload.coins);
        foreach (ServerUiWindow window in nextWindows) window.UpdateRevision(serverUiRevision);
        foreach (ServerUiHudWidget widget in nextWidgets) widget.Canvas.UpdateRevision(serverUiRevision);
        serverUiWindows.Clear();
        serverUiWindows.AddRange(nextWindows);
        serverUiById.Clear();
        foreach (KeyValuePair<string, ServerUiWindow> pair in nextById) serverUiById.Add(pair.Key, pair.Value);
        if (entriesChanged)
        {
            serverUiEntryPoints.Clear();
            serverUiEntryPoints.AddRange(nextEntries);
        }
        if (widgetsChanged)
        {
            serverUiHudWidgets.Clear();
            serverUiHudWidgets.AddRange(nextWidgets);
        }
        if (windowsChanged || entriesChanged || widgetsChanged || coinsChanged || builtInButtonsChanged)
            ServerUiChanged?.Invoke();
        if (!string.IsNullOrEmpty(payload.openWindowId) && nextById.ContainsKey(payload.openWindowId))
            ServerUiNavigationRequested?.Invoke(payload.openWindowId);
    }

    private static ServerUiEntryPoint ConvertServerUiEntryPoint(JsonServerUiEntryPoint source,
        IReadOnlyDictionary<string, ServerUiWindow> windows)
    {
        if (source == null || !ValidIdentifier(source.id) || !ValidIdentifier(source.template) ||
            !ValidIdentifier(source.zone) || !ValidIdentifier(source.behavior) ||
            !ValidIdentifier(source.targetWindowId) || !windows.ContainsKey(source.targetWindowId) ||
            !ValidText(source.text, 60) || !ValidLocalized(source.textI18n, 60) ||
            !ValidText(source.icon, 80) ||
            (!string.IsNullOrEmpty(source.icon) && !ServerUiImageAssets.Supports(source.icon)) ||
            !ValidText(source.recommendedHotkey, 24) || !ValidPlatformOnly(source.platformOnly) ||
            (source.hotkeyHint != null && ConvertHotkeyHint(source.hotkeyHint) == null) ||
            source.order < -10000 || source.order > 10000 ||
            source.priority < 0 || source.priority > 1000 || source.template != "hud_button" ||
            source.behavior != "navigate" ||
            !ValidOptionalChromeStyle(source.style)) return null;
        return new ServerUiEntryPoint(source.id, source.template, source.zone, source.order, source.priority,
            source.text, source.icon, source.behavior, source.targetWindowId, source.recommendedHotkey,
            Localized(source.text, source.textI18n), ConvertChromeStyle(source.style),
            source.platformOnly, ConvertHotkeyHint(source.hotkeyHint));
    }

    private static bool ValidPlatformOnly(string value) =>
        string.IsNullOrEmpty(value) || value == "desktop" || value == "mobile";

    private static ServerUiHotkeyHint ConvertHotkeyHint(JsonServerUiHotkeyHint source)
    {
        if (source == null) return null;
        if (!ValidText(source.text, 24) || !ValidLocalized(source.textI18n, 24) ||
            !ValidPlatformOnly(source.platformOnly) || !ValidAnchor(source.anchor) ||
            string.IsNullOrEmpty(source.anchor) || !ValidAnchor(source.pivot) ||
            string.IsNullOrEmpty(source.pivot) || !Finite(source.x) || !Finite(source.y) ||
            !Finite(source.width) || source.width < 1f || source.width > 512f ||
            !Finite(source.height) || source.height < 1f || source.height > 512f ||
            !Finite(source.fontSize) || source.fontSize < 12f || source.fontSize > 96f ||
            !Finite(source.minFontSize) || source.minFontSize < 0f ||
            source.minFontSize > source.fontSize ||
            !Finite(source.borderWidth) || source.borderWidth < 0f || source.borderWidth > 32f ||
            !Finite(source.padding) || source.padding < 0f || source.padding > 32f ||
            !ValidUiColor(source.textColor) || !ValidUiColor(source.borderColor) ||
            !ValidUiColor(source.backgroundColor) ||
            (source.fontRole != "body" && source.fontRole != "emphasis" && source.fontRole != "strong") ||
            (source.fontStyle != "normal" && source.fontStyle != "bold" && source.fontStyle != "italic") ||
            (source.align != "left" && source.align != "center" && source.align != "right")) return null;
        return new ServerUiHotkeyHint(Localized(source.text, source.textI18n))
        {
            PlatformOnly = source.platformOnly, Anchor = source.anchor, Pivot = source.pivot,
            FontRole = source.fontRole, FontStyle = source.fontStyle, Align = source.align,
            TextColor = source.textColor, BorderColor = source.borderColor,
            BackgroundColor = source.backgroundColor,
            X = source.x, Y = source.y, Width = source.width, Height = source.height,
            FontSize = source.fontSize, MinFontSize = source.minFontSize,
            BorderWidth = source.borderWidth, Padding = source.padding, AutoSize = source.autoSize,
        };
    }

    private static ServerUiBuiltInButton ConvertBuiltInButton(JsonServerUiBuiltInButton source)
    {
        if (source == null || (source.id != "settings" && source.id != "crafting")) return null;
        ServerUiHotkeyHint hint = ConvertHotkeyHint(source.hotkeyHint);
        return hint == null ? null : new ServerUiBuiltInButton(source.id, hint);
    }

    private static ServerUiHudWidget ConvertServerUiHudWidget(JsonServerUiHudWidget source, uint revision)
    {
        if (source == null || !ValidIdentifier(source.id) ||
            !(source.zone == "screen" || HudZoneRegistry.Supports(source.zone)) ||
            source.order < -10000 || source.order > 10000 ||
            source.priority < 0 || source.priority > 1000 ||
            !Finite(source.width) || !Finite(source.height) ||
            source.width <= 0f || source.height <= 0f ||
            !Finite(source.x) || !Finite(source.y) ||
            !ValidAnchor(source.anchor) || !ValidAnchor(source.pivot) ||
            !ValidPlatformOnly(source.platformOnly) ||
            (source.zone == "screen" && string.IsNullOrEmpty(source.anchor)) ||
            !ValidUiColor(source.frameColor) || !ValidPrimitiveAsset(source.frameAsset) ||
            source.primitives == null || source.primitives.Length > 128)
            return null;
        var canvas = ConvertServerUiWindow(new JsonServerUiWindow
        {
            id = source.id, template = "primitive_canvas", title = "", summary = "",
            size = "normal", width = source.width, height = source.height,
            items = Array.Empty<JsonServerUiItem>(), primitives = source.primitives,
            frameColor = string.IsNullOrEmpty(source.frameColor)
                ? (string.IsNullOrEmpty(source.frameAsset) ? "#00000000" : "#FFFFFFFF")
                : source.frameColor,
            frameAsset = source.frameAsset,
        }, revision);
        return canvas == null ? null : new ServerUiHudWidget(source.id, source.zone,
            source.order, source.priority, source.anchor, source.pivot, source.x, source.y, canvas,
            source.platformOnly);
    }

    public static bool TryConvertServerUiWindow(JsonServerUiWindow source, uint revision,
        out ServerUiWindow window)
    {
        window = ConvertServerUiWindow(source, revision);
        return window != null;
    }

    private static ServerUiWindow ConvertServerUiWindow(JsonServerUiWindow source, uint revision)
    {
        if (source == null)
        {
            Debug.LogWarning("Server UI window rejected: null window");
            return null;
        }
        var invalidFields = new List<string>();
        if (!ValidIdentifier(source.id)) invalidFields.Add("id");
        if (!ValidIdentifier(source.template)) invalidFields.Add("template");
        if (source.items == null || source.items.Length > 256) invalidFields.Add("items");
        if (!ValidText(source.title, 80)) invalidFields.Add("title");
        if (!ValidText(source.summary, 160)) invalidFields.Add("summary");
        if (!ValidLocalized(source.titleI18n, 80)) invalidFields.Add("titleI18n");
        if (!ValidLocalized(source.summaryI18n, 160)) invalidFields.Add("summaryI18n");
        if (!ValidUiColor(source.frameColor)) invalidFields.Add("frameColor");
        if (!ValidUiColor(source.modalColor)) invalidFields.Add("modalColor");
        if (!ValidPrimitiveAsset(source.frameAsset)) invalidFields.Add("frameAsset");
        if (!ValidOptionalChromeStyle(source.titleStyle)) invalidFields.Add("titleStyle");
        if (!ValidOptionalChromeStyle(source.closeStyle)) invalidFields.Add("closeStyle");
        if (!ValidAnchor(source.windowAnchor)) invalidFields.Add("windowAnchor");
        if (!Finite(source.windowX)) invalidFields.Add("windowX");
        if (!Finite(source.windowY)) invalidFields.Add("windowY");
        if (invalidFields.Count > 0)
        {
            Debug.LogWarning($"Server UI window '{source.id}' rejected fields: {string.Join(",", invalidFields)}");
            return null;
        }
        bool primitiveCanvas = source.template == "primitive_canvas";
        bool customCanvas = source.width != 0f || source.height != 0f;
        float canvasWidth = customCanvas ? source.width : 1240f;
        float canvasHeight = customCanvas ? source.height : 720f;
        if (primitiveCanvas && (!Finite(canvasWidth) || !Finite(canvasHeight) ||
            canvasWidth <= 0f || canvasHeight <= 0f))
        {
            Debug.LogWarning($"Server UI window '{source.id}' rejected canvas dimensions {canvasWidth}x{canvasHeight}");
            return null;
        }
        if (primitiveCanvas && (source.items.Length != 0 || source.primitives == null ||
            source.primitives.Length > 128 || (source.modalPrimitives?.Length ?? 0) > 64))
        {
            Debug.LogWarning($"Server UI window '{source.id}' rejected primitive array shape: items={source.items.Length}, primitives={source.primitives?.Length ?? -1}, modal={source.modalPrimitives?.Length ?? -1}");
            return null;
        }
        var primitives = new List<ServerUiPrimitive>();
        var modalPrimitives = new List<ServerUiPrimitive>();
        var primitiveIds = new HashSet<string>(StringComparer.Ordinal);
        if (primitiveCanvas)
        {
            foreach (JsonServerUiPrimitive primitive in source.primitives)
            {
                ServerUiPrimitive converted = ConvertServerUiPrimitive(primitive);
                if (converted == null || (string.IsNullOrEmpty(converted.Anchor) &&
                    (converted.X + converted.Width > canvasWidth ||
                     converted.Y + converted.Height > canvasHeight)) ||
                    !primitiveIds.Add(converted.Id))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected primitive '{primitive?.id ?? "<null>"}' kind='{primitive?.kind ?? "<null>"}' (x={primitive?.x}, y={primitive?.y}, width={primitive?.width}, height={primitive?.height}, anchor='{primitive?.anchor}')");
                    return null;
                }
                primitives.Add(converted);
            }
            foreach (JsonServerUiPrimitive primitive in source.modalPrimitives ?? Array.Empty<JsonServerUiPrimitive>())
            {
                ServerUiPrimitive converted = ConvertServerUiPrimitive(primitive);
                if (converted == null || (string.IsNullOrEmpty(converted.Anchor) &&
                    (converted.X + converted.Width > canvasWidth ||
                     converted.Y + converted.Height > canvasHeight)) ||
                    !primitiveIds.Add(converted.Id))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected modal primitive '{primitive?.id ?? "<null>"}' kind='{primitive?.kind ?? "<null>"}'");
                    return null;
                }
                modalPrimitives.Add(converted);
            }
            foreach (ServerUiPrimitive primitive in primitives)
                if (primitive.Kind == "button" && !string.IsNullOrEmpty(primitive.InputId) &&
                    (!primitiveIds.Contains(primitive.InputId) ||
                     !primitives.Exists(candidate => candidate.Id == primitive.InputId && candidate.Kind == "input") &&
                     !modalPrimitives.Exists(candidate => candidate.Id == primitive.InputId && candidate.Kind == "input")))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected button '{primitive.Id}' inputId='{primitive.InputId}'");
                    return null;
                }
            foreach (ServerUiPrimitive primitive in modalPrimitives)
                if (primitive.Kind == "button" && !string.IsNullOrEmpty(primitive.InputId) &&
                    !primitives.Exists(candidate => candidate.Id == primitive.InputId && candidate.Kind == "input") &&
                     !modalPrimitives.Exists(candidate => candidate.Id == primitive.InputId && candidate.Kind == "input"))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected modal button '{primitive.Id}' inputId='{primitive.InputId}'");
                    return null;
                }
            foreach (ServerUiPrimitive primitive in primitives)
                if (!string.IsNullOrEmpty(primitive.FilterInputId) &&
                    ((primitive.Kind != "list" && primitive.Kind != "grid") ||
                     !primitives.Exists(candidate => candidate.Id == primitive.FilterInputId &&
                         candidate.Kind == "input")))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected filter on primitive '{primitive.Id}' inputId='{primitive.FilterInputId}'");
                    return null;
                }
            foreach (ServerUiPrimitive primitive in modalPrimitives)
                if (!string.IsNullOrEmpty(primitive.FilterInputId) &&
                    ((primitive.Kind != "list" && primitive.Kind != "grid") ||
                     !modalPrimitives.Exists(candidate => candidate.Id == primitive.FilterInputId &&
                         candidate.Kind == "input")))
                {
                    Debug.LogWarning($"Server UI window '{source.id}' rejected modal filter on primitive '{primitive.Id}' inputId='{primitive.FilterInputId}'");
                    return null;
                }
            if (!ValidPrimitiveParents(primitives) || !ValidPrimitiveParents(modalPrimitives))
            {
                Debug.LogWarning($"Server UI window '{source.id}' rejected primitive hierarchy");
                return null;
            }
        }
        var items = new List<ServerUiItem>(source.items.Length);
        foreach (JsonServerUiItem item in source.items)
        {
            if (item == null || !ValidIdentifier(item.key) || !ValidText(item.title, 80) ||
                !ValidLocalized(item.titleI18n, 80) ||
                (item.fields?.Length ?? 0) > 16 || (item.actions?.Length ?? 0) > 8) continue;
            bool isEmpty = item.kind == "empty";
            if (isEmpty)
            {
                if (item.itemId != 0 || (item.fields?.Length ?? 0) != 0 ||
                    (item.actions?.Length ?? 0) != 0) continue;
                items.Add(new ServerUiItem(item.key, 0, string.Empty, null, null, null, true));
                continue;
            }
            if (item.itemId == 0 || (!string.IsNullOrEmpty(item.kind) && item.kind != "item")) continue;
            var fields = new List<ServerUiField>();
            foreach (JsonServerUiField field in item.fields ?? Array.Empty<JsonServerUiField>())
                    if (field != null && ValidText(field.label, 60) && ValidText(field.value, 160) &&
                      ValidLocalized(field.labelI18n, 60) && ValidLocalized(field.valueI18n, 160) &&
                      ValidText(field.source, 40))
                    fields.Add(new ServerUiField(field.label, field.value, field.source,
                        Localized(field.label, field.labelI18n), Localized(field.value, field.valueI18n)));
            var actions = new List<ServerUiAction>();
            foreach (JsonServerUiAction action in item.actions ?? Array.Empty<JsonServerUiAction>())
            {
                string behavior = string.IsNullOrEmpty(action?.behavior) ? "server" : action.behavior;
                if (action != null && ValidIdentifier(action.id) && ValidText(action.text, 60) &&
                    ValidLocalized(action.textI18n, 60) &&
                    action.requiredItemCount >= 0 && action.requiredItemCount <= 65535 &&
                    (behavior == "server" || behavior == "platform_purchase") &&
                    ValidText(action.argument, 80))
                    actions.Add(new ServerUiAction(action.id, action.text, action.enabled, action.requiredItemCount,
                        behavior, action.argument, Localized(action.text, action.textI18n)));
            }
            items.Add(new ServerUiItem(item.key, item.itemId, item.title, fields.ToArray(), actions.ToArray(),
                Localized(item.title, item.titleI18n), false, DecodeServerUiComponents(item.componentsNbt)));
        }
        return new ServerUiWindow(source.id, source.template, source.title, source.size, source.summary,
            revision, items.ToArray(), Localized(source.title, source.titleI18n),
            Localized(source.summary, source.summaryI18n), primitives.ToArray(), modalPrimitives.ToArray(),
            canvasWidth, canvasHeight, source.frameColor, source.frameAsset, source.modalColor,
            ConvertChromeStyle(source.titleStyle), ConvertChromeStyle(source.closeStyle),
            Optional(source.windowAnchor), source.windowX, source.windowY);
    }

    private static ServerUiChromeStyle ConvertChromeStyle(JsonServerUiChromeStyle source)
    {
        if (source == null || IsEmptyChromeStyle(source)) return null;
        if (!ValidAnchor(source.anchor) || !ValidAnchor(source.pivot) ||
            !Finite(source.x) || !Finite(source.y) ||
            !Finite(source.width) || source.width <= 0f ||
            !Finite(source.height) || source.height <= 0f ||
            !Finite(source.fontSize) || source.fontSize < 12f || source.fontSize > 96f ||
            !Finite(source.minFontSize) || source.minFontSize < 0f ||
            (source.minFontSize > 0f && (!source.autoSize || source.minFontSize < 12f ||
                source.minFontSize > source.fontSize)) ||
            !Finite(source.padding) || source.padding < 0f || source.padding > 100f ||
            !ValidUiColor(source.color) || !ValidUiColor(source.backgroundColor) ||
            (!string.IsNullOrEmpty(source.fontStyle) && source.fontStyle != "normal" &&
             source.fontStyle != "bold" && source.fontStyle != "italic") ||
            (!string.IsNullOrEmpty(source.verticalAlign) && source.verticalAlign != "top" &&
             source.verticalAlign != "middle" && source.verticalAlign != "bottom") ||
            !ValidPrimitiveAsset(source.asset) || !ValidText(source.text, 40) ||
            (!string.IsNullOrEmpty(source.align) && source.align != "left" && source.align != "center" &&
             source.align != "right")) return null;
        return new ServerUiChromeStyle { Anchor = Optional(source.anchor), Pivot = Optional(source.pivot),
            X = source.x, Y = source.y, Width = source.width, Height = source.height,
            FontSize = source.fontSize, Padding = source.padding, Align = source.align,
            Color = source.color, BackgroundColor = source.backgroundColor,
            FontStyle = source.fontStyle, VerticalAlign = source.verticalAlign,
            Asset = source.asset, Text = source.text, Hidden = source.hidden,
            AutoSize = source.autoSize, MinFontSize = source.minFontSize };
    }

    private static bool ValidOptionalChromeStyle(JsonServerUiChromeStyle source) =>
        source == null || IsEmptyChromeStyle(source) || ConvertChromeStyle(source) != null;

    private static bool IsEmptyChromeStyle(JsonServerUiChromeStyle source) =>
        source != null && string.IsNullOrEmpty(source.anchor) && string.IsNullOrEmpty(source.pivot) &&
        source.x == 0f && source.y == 0f && source.width == 0f && source.height == 0f &&
        source.fontSize == 0f && source.padding == 0f && source.minFontSize == 0f && !source.autoSize &&
        string.IsNullOrEmpty(source.align) &&
        string.IsNullOrEmpty(source.color) && string.IsNullOrEmpty(source.backgroundColor) &&
        string.IsNullOrEmpty(source.fontStyle) && string.IsNullOrEmpty(source.verticalAlign) &&
        string.IsNullOrEmpty(source.asset) && string.IsNullOrEmpty(source.text) && !source.hidden;

    private static string Optional(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static bool ValidAnchor(string value) => string.IsNullOrEmpty(value) ||
        value == "top_left" || value == "top_center" || value == "top_right" ||
        value == "center_left" || value == "center" || value == "center_right" ||
        value == "bottom_left" || value == "bottom_center" || value == "bottom_right";

    private static bool ValidUiColor(string value) => string.IsNullOrEmpty(value) ||
        ColorUtility.TryParseHtmlString(value, out _);

    private static ServerUiPrimitive ConvertServerUiPrimitive(JsonServerUiPrimitive value)
    {
        if (value == null || !ValidIdentifier(value.id) ||
            !ValidPrimitiveKind(value.kind) ||
            !ValidText(value.text, 160) || !ValidLocalized(value.textI18n, 160) ||
            !Finite(value.x) || !Finite(value.y) || !Finite(value.width) || !Finite(value.height) ||
            (string.IsNullOrEmpty(value.anchor) && (value.x < 0f || value.y < 0f)) ||
            value.width <= 0f || value.height <= 0f ||
            !Finite(value.fontSize) || value.fontSize < (PrimitiveNeedsFont(value.kind) ? 12f : 0f) ||
            value.fontSize > 48f ||
            !Finite(value.minFontSize) || value.minFontSize < 0f ||
            (value.minFontSize > 0f && (!value.autoSize || !PrimitiveNeedsFont(value.kind) ||
                value.minFontSize < 12f || value.minFontSize > value.fontSize)) ||
            (!string.IsNullOrEmpty(value.align) && value.align != "left" && value.align != "center" && value.align != "right") ||
            !ValidUiColor(value.color) || !ValidAnchor(value.anchor) ||
            !ValidPlatformOnly(value.platformOnly) ||
            !ValidAnchor(value.pivot) || !ValidUiColor(value.textColor) ||
            !ValidUiColor(value.backgroundColor) ||
            (!string.IsNullOrEmpty(value.fontStyle) && value.fontStyle != "normal" &&
             value.fontStyle != "bold" && value.fontStyle != "italic") ||
            (!string.IsNullOrEmpty(value.fontRole) && value.fontRole != "body" &&
             value.fontRole != "emphasis" && value.fontRole != "strong") ||
            (!string.IsNullOrEmpty(value.verticalAlign) && value.verticalAlign != "top" &&
             value.verticalAlign != "middle" && value.verticalAlign != "bottom") ||
            !Finite(value.padding) || value.padding < 0f || value.padding > 100f) return null;
        if ((!string.IsNullOrEmpty(value.parentId) && !ValidIdentifier(value.parentId)) ||
            !ValidPrimitiveAsset(value.asset) || value.itemId < 0 || value.itemId > 65535 ||
            !ValidServerUiComponents(value.componentsNbt) ||
            (!string.IsNullOrEmpty(value.componentsNbt) &&
                (value.kind != "item_icon" && value.kind != "item_slot" ||
                 !string.IsNullOrEmpty(value.containerKind))) ||
            value.count < 0 || value.count > 65535 || value.slot < 0 || value.slot > 255 ||
            value.columns < 0 || value.columns > 16 || !Finite(value.spacing) || value.spacing < 0f ||
            value.spacing > 64f || !Finite(value.value) || !Finite(value.min) || !Finite(value.max) ||
            value.page < 0 || value.page > 10000 || value.pageSize < 0 || value.pageSize > 128 ||
            (!string.IsNullOrEmpty(value.sort) && value.sort != "none" && value.sort != "text_asc" &&
             value.sort != "text_desc") ||
            (!string.IsNullOrEmpty(value.filterInputId) && !ValidIdentifier(value.filterInputId)) ||
            !Finite(value.step) || !Finite(value.targetX) || !Finite(value.targetZ) ||
            !Finite(value.fillRate) || Mathf.Abs(value.fillRate) > 1000000f ||
            (!string.IsNullOrEmpty(value.fillDirection) && value.fillDirection != "left_to_right" &&
             value.fillDirection != "right_to_left" && value.fillDirection != "bottom_to_top" &&
             value.fillDirection != "top_to_bottom") ||
            !Finite(value.durationSeconds) || value.durationSeconds < 0f || value.durationSeconds > 3600f ||
            value.endsAt < 0 || value.endsAt > 10000000000000L ||
            !ValidText(value.error, 160) || !ValidText(value.tooltip, 512) ||
            (!string.IsNullOrEmpty(value.inputType) && value.inputType != "text" && value.inputType != "number") ||
            (!string.IsNullOrEmpty(value.containerKind) && value.containerKind != "player_inventory" &&
             value.containerKind != "player_equipment" && value.containerKind != "chest" &&
             value.containerKind != "furnace") ||
            (value.options?.Length ?? 0) > 16) return null;
        foreach (string option in value.options ?? Array.Empty<string>())
            if (!ValidText(option, 80)) return null;
        bool hasOptionLabels = value.optionsI18n != null &&
            (value.optionsI18n.ru != null || value.optionsI18n.en != null);
        if (hasOptionLabels)
        {
            if (value.optionsI18n.ru == null || value.optionsI18n.en == null ||
                value.optionsI18n.ru.Length != (value.options?.Length ?? 0) ||
                value.optionsI18n.en.Length != (value.options?.Length ?? 0)) return null;
            foreach (string option in value.optionsI18n.ru)
                if (!ValidText(option, 80)) return null;
            foreach (string option in value.optionsI18n.en)
                if (!ValidText(option, 80)) return null;
        }
        if ((value.kind == "image" || value.kind == "filled_image" || value.kind == "stat_icons") && string.IsNullOrEmpty(value.asset))
            return null;
        if (value.kind == "filled_image" && (value.max <= value.min ||
            value.value < value.min || value.value > value.max ||
            string.IsNullOrEmpty(value.fillDirection))) return null;
        if (value.kind == "toggle" && value.value != 0f && value.value != 1f) return null;
        if (value.kind == "stat_icons" && value.max - value.min > 20f) return null;
        if ((value.kind == "item_icon" || value.kind == "item_slot") &&
            value.itemId == 0 && string.IsNullOrEmpty(value.containerKind)) return null;
        if ((value.kind == "slider" || value.kind == "stepper" || value.kind == "progress" ||
             value.kind == "stat_icons") &&
            (value.max <= value.min || value.value < value.min || value.value > value.max)) return null;
        if ((value.kind == "slider" || value.kind == "stepper") && value.step <= 0f) return null;
        if ((value.kind == "tabs" || value.kind == "dropdown") &&
            ((value.options?.Length ?? 0) == 0 || value.selectedIndex < 0 ||
             value.selectedIndex >= value.options.Length)) return null;
        if (value.kind == "input" && (value.maxLength < 1 || value.maxLength > 80 ||
            (!string.IsNullOrEmpty(value.changeActionId) && !ValidIdentifier(value.changeActionId)))) return null;
        if (PrimitiveHasAction(value.kind) &&
            ((value.behavior != "navigate" && value.behavior != "server") ||
             (value.behavior == "navigate" && !ValidIdentifier(value.targetWindowId)) ||
             (value.behavior == "server" && !ValidIdentifier(value.actionId)) ||
             !ValidText(value.selection, 80) || !ValidText(value.inputId, 80))) return null;
        return new ServerUiPrimitive(value.id, value.kind, value.x, value.y, value.width, value.height,
            value.text, value.color, value.fontSize, Optional(value.align), value.enabled, value.behavior,
            value.targetWindowId, value.actionId, value.selection, value.inputId, value.maxLength,
            Localized(value.text, value.textI18n), value.changeActionId, new ServerUiPrimitiveOptions
            {
                ParentId = Optional(value.parentId), Asset = Optional(value.asset), ContainerKind = Optional(value.containerKind),
                Components = DecodeServerUiComponents(value.componentsNbt),
                InputType = Optional(value.inputType), Error = value.error, Tooltip = value.tooltip,
                ItemId = value.itemId, Count = value.count,
                ContainerId = value.containerId, Slot = value.slot, Columns = value.columns,
                SelectedIndex = value.selectedIndex, Value = value.value, Min = value.min, Max = value.max,
                Step = value.step, Spacing = value.spacing, TargetX = value.targetX, TargetZ = value.targetZ,
                DurationSeconds = value.durationSeconds, EndsAt = value.endsAt, Options = value.options,
                FillRate = value.fillRate, FillDirection = Optional(value.fillDirection),
                OptionsRu = value.optionsI18n?.ru, OptionsEn = value.optionsI18n?.en,
                FilterInputId = Optional(value.filterInputId), Sort = Optional(value.sort), Page = value.page,
                PageSize = value.pageSize,
                Hidden = value.hidden, Pending = value.pending, Required = value.required,
                Anchor = Optional(value.anchor), Pivot = Optional(value.pivot), TextColor = value.textColor,
                PlatformOnly = value.platformOnly,
                BackgroundColor = value.backgroundColor, FontStyle = value.fontStyle,
                FontRole = Optional(value.fontRole),
                VerticalAlign = value.verticalAlign, Padding = value.padding,
                AutoSize = value.autoSize, MinFontSize = value.minFontSize,
            });
    }

    private static bool ValidPrimitiveKind(string kind) =>
        kind == "panel" || kind == "text" || kind == "button" || kind == "input" ||
        kind == "group" || kind == "scroll" || kind == "list" || kind == "grid" || kind == "row" ||
        kind == "spacer" || kind == "divider" || kind == "section" || kind == "image" ||
        kind == "filled_image" ||
        kind == "item_icon" || kind == "item_slot" || kind == "progress" || kind == "compass" ||
        kind == "stat_icons" || kind == "timer" || kind == "distance" || kind == "badge" ||
        kind == "tabs" || kind == "toggle" || kind == "slider" || kind == "stepper" ||
        kind == "dropdown" || kind == "notification" || kind == "avatar";

    private static bool PrimitiveNeedsFont(string kind) =>
        kind == "text" || kind == "button" || kind == "input" || kind == "section" ||
        kind == "timer" || kind == "distance" || kind == "badge" || kind == "tabs" ||
        kind == "toggle" || kind == "slider" || kind == "stepper" || kind == "dropdown" ||
        kind == "notification" || kind == "avatar";

    private static bool ValidPrimitiveAsset(string asset) =>
        string.IsNullOrEmpty(asset) || ServerUiImageAssets.Supports(asset);

    private static bool ValidPrimitiveParents(List<ServerUiPrimitive> primitives)
    {
        var byId = new Dictionary<string, ServerUiPrimitive>(StringComparer.Ordinal);
        foreach (ServerUiPrimitive primitive in primitives) byId.Add(primitive.Id, primitive);
        foreach (ServerUiPrimitive primitive in primitives)
        {
            string parentId = primitive.ParentId;
            var ancestors = new HashSet<string>(StringComparer.Ordinal) { primitive.Id };
            while (!string.IsNullOrEmpty(parentId))
            {
                if (!ancestors.Add(parentId) || !byId.TryGetValue(parentId, out ServerUiPrimitive parent) ||
                    (parent.Kind != "group" && parent.Kind != "scroll" && parent.Kind != "list" &&
                     parent.Kind != "grid" && parent.Kind != "row" && parent.Kind != "section" &&
                     parent.Kind != "panel" && parent.Kind != "button")) return false;
                if (parentId == primitive.ParentId && string.IsNullOrEmpty(primitive.Anchor) &&
                    (primitive.X + primitive.Width > parent.Width || primitive.Y + primitive.Height > parent.Height))
                    return false;
                parentId = parent.ParentId;
            }
        }
        return true;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static ItemComponents DecodeServerUiComponents(string encoded)
    {
        if (string.IsNullOrEmpty(encoded)) return null;
        try
        {
            if (encoded.Length > ItemTagCodec.MaximumEncodedBytes * 2) return null;
            byte[] bytes = Convert.FromBase64String(encoded);
            return ItemTagCodec.Decode(bytes, 0, bytes.Length);
        }
        catch (Exception) { return null; }
    }

    private static bool ValidServerUiComponents(string encoded)
    {
        if (string.IsNullOrEmpty(encoded)) return true;
        if (encoded.Length > ItemTagCodec.MaximumEncodedBytes * 2) return false;
        try
        {
            byte[] bytes = Convert.FromBase64String(encoded);
            _ = ItemTagCodec.Decode(bytes, 0, bytes.Length);
            return true;
        }
        catch (Exception) { return false; }
    }

    private static bool ValidIdentifier(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 80;
    private static bool ValidText(string value, int maximum) => value == null || value.Length <= maximum;
    private static bool ValidLocalized(JsonLocalizedText value, int maximum) =>
        value == null || (ValidText(value.ru, maximum) && ValidText(value.en, maximum));
    private static LocalizedValue Localized(string legacy, JsonLocalizedText value) =>
        new LocalizedValue(legacy, value?.ru, value?.en);

    private void OnServerError(JsonNetworkResponse message)
    {
        JsonWelcomePayload error = message?.payload;
        if (error != null && error.opcode == (int)BinaryOpcode.ContainerMove &&
            message.requestId != 0 && message.requestId == activeMoveRequestId)
            CompletePendingMove();
        BlockPosition? rejectedPosition = null;
        if (error != null && error.opcode == (int)BinaryOpcode.CompleteBreaking)
        {
            // Older servers omit the binary request ID. Only infer a match if
            // there is exactly one speculative completion in flight.
            uint requestId = message.requestId;
            if (requestId == 0 && pendingBreaks.Count == 1)
                foreach (uint candidate in pendingBreaks.Keys) requestId = candidate;
            if (pendingBreaks.TryGetValue(requestId, out PendingBreak pending))
            {
                rejectedPosition = pending.Position;
                // A durable furnace failure can be reported after the server
                // has already removed the block and queued recovery.
                if (error.applied) ForgetPendingBreak(requestId);
                else RollbackPendingBreak(requestId);
            }
        }
        ActionRejected?.Invoke(new SessionActionRejectedEvent(
            MapRejectionReason(error?.code),
            error != null && error.opcode > 0 ? error.opcode.ToString() : string.Empty,
            error?.messageI18n == null ? error?.message ?? "Server rejected action" :
                GameLocalization.Select(error.messageI18n.ru, error.messageI18n.en), rejectedPosition));
    }

    private void ForgetPendingBreak(uint requestId)
    {
        if (!pendingBreaks.TryGetValue(requestId, out PendingBreak pending)) return;
        pendingBreaks.Remove(requestId);
        pendingBreakPositions.Remove(pending.Position);
    }

    private void RollbackPendingBreak(uint requestId)
    {
        if (!pendingBreaks.TryGetValue(requestId, out PendingBreak pending)) return;
        ForgetPendingBreak(requestId);
        Vector3Int position = pending.Position.ToVector3Int();
        Chunk chunk = world.GetChunkFromVector3(position);
        if (!ReferenceEquals(chunk, pending.Chunk) || !chunk.IsVoxelMapPopulated ||
            chunk.GetVoxel(position) != 0) return;
        chunk.EditVoxelWithState(position, (Items)VoxelUtils.GetBlockID(pending.OriginalVoxel),
            VoxelUtils.GetBlockState(pending.OriginalVoxel));
    }

    private void RollbackAllPendingBreaks()
    {
        var requestIds = new List<uint>(pendingBreaks.Keys);
        foreach (uint requestId in requestIds) RollbackPendingBreak(requestId);
    }

    public static SessionRejectionReason MapRejectionReason(string code)
    {
        switch (code)
        {
            case "disconnected": return SessionRejectionReason.Disconnected;
            case "invalid_position": return SessionRejectionReason.InvalidPosition;
            case "invalid_state": return SessionRejectionReason.InvalidState;
            case "dead": return SessionRejectionReason.InvalidState;
            case "out_of_range": return SessionRejectionReason.OutOfRange;
            case "too_fast": return SessionRejectionReason.TooFast;
            case "inventory_full": return SessionRejectionReason.InventoryFull;
            case "conflict": return SessionRejectionReason.Conflict;
            case "revision_conflict": return SessionRejectionReason.Conflict;
            case "rate_limited": return SessionRejectionReason.RateLimited;
            case "collision": return SessionRejectionReason.Collision;
            case "unsupported": return SessionRejectionReason.Unsupported;
            default: return SessionRejectionReason.Unknown;
        }
    }

    private void OnBlockChanged(BlockChangedPacket packet)
    {
        if (pendingBreakPositions.TryGetValue(packet.Position, out uint requestId))
            ForgetPendingBreak(requestId);
        int chunkX = Mathf.FloorToInt((float)packet.Position.X / VoxelData.ChunkWidth);
        int chunkZ = Mathf.FloorToInt((float)packet.Position.Z / VoxelData.ChunkWidth);
        long chunkKey = ChunkKey(chunkX, chunkZ);
        if (pendingSnapshots.TryGetValue(chunkKey, out ChunkSnapshotPacket pending))
        {
            int localX = ((packet.Position.X % VoxelData.ChunkWidth) + VoxelData.ChunkWidth) % VoxelData.ChunkWidth;
            int localZ = ((packet.Position.Z % VoxelData.ChunkWidth) + VoxelData.ChunkWidth) % VoxelData.ChunkWidth;
            int flatIndex = packet.Position.Y * VoxelData.ChunkWidth * VoxelData.ChunkWidth +
                            localX * VoxelData.ChunkWidth + localZ;
            if (flatIndex >= 0 && flatIndex < pending.Voxels.Length)
                pending.Voxels[flatIndex] = packet.Voxel;
            BlockChanged?.Invoke(new BlockChangedEvent(packet.Position, packet.Voxel));
            return;
        }

        var position = packet.Position.ToVector3Int();
        Chunk chunk = world.GetChunkFromVector3(position);
        if (chunk == null || !chunk.IsVoxelMapPopulated)
            return;

        Items block = (Items)VoxelUtils.GetBlockID(packet.Voxel);
        byte state = VoxelUtils.GetBlockState(packet.Voxel);
        chunk.EditVoxelWithState(position, block, state, false);
        BlockChanged?.Invoke(new BlockChangedEvent(packet.Position, packet.Voxel));
    }

    public void RequestChunk(int chunkX, int chunkZ)
    {
        // World streaming starts before the join handshake completes. Do not
        // occupy a request slot for a packet NetworkManager cannot send yet.
        if (!network.CanSendChunkRequests)
            return;

        long key = ChunkKey(chunkX, chunkZ);
        float now = Time.realtimeSinceStartup;

        if (requestedChunks.TryGetValue(key, out ChunkRequestState request))
        {
            if (pendingSnapshots.ContainsKey(key) || now - request.SentAt < network.ChunkRequestTimeoutSeconds)
                return;

            // The response was lost or rejected. Keep the same concurrency slot
            // and refresh its timestamp before retrying the full chunk request.
            requestedChunks[key] = new ChunkRequestState(request.Generation, now);
            network.SendChunkRequest(chunkX, chunkZ, request.Generation);
            return;
        }

        if (requestedChunks.Count >= network.MaximumConcurrentChunkRequests)
            return;

        uint generation = chunkRequests.Begin(new ChunkPosition(chunkX, chunkZ));
        requestedChunks.Add(key, new ChunkRequestState(generation, now));
        network.SendChunkRequest(chunkX, chunkZ, generation);
    }

    public bool TryTakeChunk(int chunkX, int chunkZ, out ushort[] voxels)
    {
        long key = ChunkKey(chunkX, chunkZ);
        if (!pendingSnapshots.TryGetValue(key, out ChunkSnapshotPacket snapshot))
        {
            voxels = null;
            return false;
        }
        pendingSnapshots.Remove(key);
        requestedChunks.Remove(key);
        voxels = snapshot.Voxels;
        return true;
    }

    public void ForgetChunk(int chunkX, int chunkZ)
    {
        var forgottenBreaks = new List<uint>();
        foreach (KeyValuePair<uint, PendingBreak> entry in pendingBreaks)
            if (Mathf.FloorToInt((float)entry.Value.Position.X / VoxelData.ChunkWidth) == chunkX &&
                Mathf.FloorToInt((float)entry.Value.Position.Z / VoxelData.ChunkWidth) == chunkZ)
                forgottenBreaks.Add(entry.Key);
        foreach (uint requestId in forgottenBreaks) ForgetPendingBreak(requestId);
        long key = ChunkKey(chunkX, chunkZ);
        pendingSnapshots.Remove(key);
        requestedChunks.Remove(key);
        var position = new ChunkPosition(chunkX, chunkZ);
        uint generation = chunkRequests.CurrentOrDefault(position);
        chunkRequests.End(position);
        network.SendChunkRelease(chunkX, chunkZ, generation);
    }

    private void OnChunkSnapshot(ChunkSnapshotPacket snapshot)
    {
        long key = ChunkKey(snapshot.ChunkX, snapshot.ChunkZ);
        var position = new ChunkPosition(snapshot.ChunkX, snapshot.ChunkZ);
        if (!requestedChunks.TryGetValue(key, out ChunkRequestState request) ||
            request.Generation != snapshot.Generation || !chunkRequests.IsCurrent(position, snapshot.Generation))
            return;
        pendingSnapshots[key] = snapshot;
    }

    private static long ChunkKey(int x, int z)
    {
        return ((long)x << 32) | (uint)z;
    }

    private void OnConnectionStateChanged(NetworkConnectionState state)
    {
        if (state != NetworkConnectionState.Reconnecting && state != NetworkConnectionState.Offline)
            return;
        RollbackAllPendingBreaks();
        pendingMoves.Clear();
        activeMoveRequestId = 0;
        RebuildPredictedInventory();
        pendingSnapshots.Clear();
        requestedChunks.Clear();
        chunkRequests.ResetActive();
        furnaceRevisions.Clear();
        hasActiveBreak = false;
        CloseTransientContainers(false);
        ClearServerUi();
    }

    private void OnSessionInterrupted()
    {
        RollbackAllPendingBreaks();
        pendingMoves.Clear();
        activeMoveRequestId = 0;
        RebuildPredictedInventory();
        if (hasActiveBreak)
            CancelBreaking();
        CloseTransientContainers(true);
    }

    private void ClearServerUi()
    {
        waitingForUiResync = false;
        if (serverUiWindows.Count == 0 && serverUiById.Count == 0 &&
            serverUiEntryPoints.Count == 0 && serverUiHudWidgets.Count == 0 &&
            serverUiRevision == 0 && coins == 0) return;
        serverUiRevision = 0;
        coins = 0;
        serverUiWindows.Clear();
        serverUiById.Clear();
        serverUiEntryPoints.Clear();
        serverUiHudWidgets.Clear();
        ServerUiChanged?.Invoke();
    }

    private void CloseTransientContainers(bool notifyServer)
    {
        var transientAddresses = new List<ContainerAddress>();
        foreach (ItemContainerModel container in Containers.All)
        {
            if (container.Address.Kind != ContainerKind.PlayerInventory && container.Address.Kind != ContainerKind.PlayerEquipment)
                transientAddresses.Add(container.Address);
        }
        foreach (ContainerAddress address in transientAddresses)
        {
            if (notifyServer)
                network.SendCloseContainer(address);
            if (Containers.Close(address))
                ContainerClosed?.Invoke(address);
            authoritativeContainers.Remove(address);
        }
    }

    public InventorySlotState GetSlot(int slot)
    {
        return playerInventory.TryGetSlot(slot, out InventorySlotState state) ? state : default;
    }

    public ItemComponents GetSlotComponents(int slot) => playerInventory.GetItem(slot)?.Components;

    public void SelectSlot(int slot)
    {
        if (!IsReady || slot < 0 || slot >= 6 || selectedSlot == slot)
            return;
        selectedSlot = slot;
        SelectedSlotChanged?.Invoke(slot);
        network.SendSelectedHotbarSlot(slot);
    }

    private void OnInventorySnapshot(JsonWelcomePayload snapshot)
    {
        if (snapshot == null)
            return;
        selectedSlot = Mathf.Clamp(snapshot.selectedHotbarSlot, 0, 5);
        SelectedSlotChanged?.Invoke(selectedSlot);
        var values = new InventorySlotState[playerInventory.SlotCount];
        for (int slot = 0; slot < values.Length; slot++)
        {
            JsonInventorySlot value = snapshot.slots != null && slot < snapshot.slots.Length ? snapshot.slots[slot] : null;
            values[slot] = value == null ? default : new InventorySlotState(value.itemId, value.count);
        }
        if (!authoritativeContainers[playerInventory.Address].ApplySnapshot(snapshot.revision, values)) return;
        if (pendingMoves.Count > 0 && activeMoveRequestId == 0) RebuildPredictedInventory();
        else if (pendingMoves.Count == 0 && playerInventory.ApplySnapshot(snapshot.revision, values))
            for (int slot = 0; slot < values.Length; slot++) SlotChanged?.Invoke(slot, values[slot]);
    }

    private void OnContainerSlotChanged(ContainerSlotChangedPacket change)
    {
        if (!Containers.TryGet(change.Container, out ItemContainerModel container) ||
            change.Slot >= container.SlotCount) return;
        var state = new InventorySlotState(change.ItemId, change.Count);
        ItemContainerModel authoritative = GetAuthoritativeContainer(container);
        if (!authoritative.ApplySlot(change.Revision, change.Slot, state, change.Components)) return;
        if (pendingMoves.Count > 0 && activeMoveRequestId == 0) RebuildPredictedInventory();
        else if (pendingMoves.Count == 0 && container.ApplySlot(change.Revision, change.Slot, state, change.Components) &&
            ReferenceEquals(container, playerInventory)) SlotChanged?.Invoke(change.Slot, state);
    }

    private void OnContainerSnapshot(ContainerSnapshotPacket snapshot)
    {
        bool wasOpen = Containers.TryGet(snapshot.Container, out ItemContainerModel container);
        if (!wasOpen)
            container = Containers.Open(snapshot.Container, snapshot.Slots.Length, true);
        if (!wasOpen && !snapshot.Container.Equals(ContainerAddress.PlayerInventory)) ContainerOpened?.Invoke(snapshot.Container);
        if (snapshot.Slots.Length != container.SlotCount) return;
        if (ReferenceEquals(container, playerInventory))
        {
            selectedSlot = Mathf.Clamp(snapshot.SelectedHotbarSlot, 0, 5);
            SelectedSlotChanged?.Invoke(selectedSlot);
        }
        if (!GetAuthoritativeContainer(container).ApplySnapshot(snapshot.Revision, snapshot.Slots)) return;
        if (pendingMoves.Count > 0 && activeMoveRequestId == 0) RebuildPredictedInventory();
        else if (pendingMoves.Count == 0 && container.ApplySnapshot(snapshot.Revision, snapshot.Slots) && ReferenceEquals(container, playerInventory))
            for (int slot = 0; slot < snapshot.Slots.Length; slot++) SlotChanged?.Invoke(slot, playerInventory.GetSlot(slot));
    }

    public SessionActionResult MoveItem(ContainerMoveCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        var projection = CopyVisibleContainers();
        if (!TryApplyPredictedMove(projection, command))
            return SessionActionResult.Rejected(SessionRejectionReason.Conflict);
        pendingMoves.Add(command);
        RebuildPredictedInventory();
        SendNextContainerMove();
        return SessionActionResult.Pending();
    }

    private ItemContainerModel GetAuthoritativeContainer(ItemContainerModel visible)
    {
        if (authoritativeContainers.TryGetValue(visible.Address, out ItemContainerModel existing)) return existing;
        var authoritative = new ItemContainerModel(visible.Address, visible.SlotCount, true, visible.Rules);
        authoritativeContainers.Add(visible.Address, authoritative);
        return authoritative;
    }

    private static InventoryItem[] CopyItems(ItemContainerModel container)
    {
        var items = new InventoryItem[container.SlotCount];
        for (int slot = 0; slot < items.Length; slot++) items[slot] = container.GetItem(slot);
        return items;
    }

    private static ItemContainerModel CopyForPrediction(ItemContainerModel container)
    {
        var copy = new ItemContainerModel(container.Address, container.SlotCount, false, container.Rules);
        copy.ApplySnapshot(container.Revision, CopyItems(container));
        return copy;
    }

    private Dictionary<ContainerAddress, ItemContainerModel> CopyVisibleContainers()
    {
        var copies = new Dictionary<ContainerAddress, ItemContainerModel>();
        foreach (ItemContainerModel container in Containers.All)
            copies.Add(container.Address, CopyForPrediction(container));
        return copies;
    }

    private static int MaxStackForPrediction(Items item) => ItemRegistry.Types.TryGetValue(item, out ItemType type)
        ? Mathf.Max(1, type.MaxStackSize) : StackTypes.Default;

    private static bool TryApplyPredictedMove(Dictionary<ContainerAddress, ItemContainerModel> copies,
        ContainerMoveCommand command)
    {
        if (!copies.TryGetValue(command.Source.Container, out ItemContainerModel source) ||
            !copies.TryGetValue(command.Destination.Container, out ItemContainerModel destination) ||
            command.Source.Slot < 0 || command.Source.Slot >= source.SlotCount) return false;
        if (command.Operation == ContainerMoveOperation.Move)
            return source.TryMoveTo(destination, command.Source.Slot, command.Destination.Slot,
                command.Count, MaxStackForPrediction);
        if (command.Operation != ContainerMoveOperation.QuickMove ||
            ReferenceEquals(source, destination) || destination.Kind == ContainerKind.PlayerEquipment) return false;

        InventoryItem moving = source.GetItem(command.Source.Slot);
        if (moving == null) return false;
        bool changed = false;
        for (int pass = 0; pass < 2; pass++)
            for (int slot = 0; slot < destination.SlotCount; slot++)
            {
                InventoryItem target = destination.GetItem(slot);
                bool matching = target != null && target.Item == moving.Item &&
                    (target.Components?.ContentEquals(moving.Components) ?? moving.Components == null);
                if (pass == 0 ? !matching : target != null) continue;
                changed = source.TryMoveTo(destination, command.Source.Slot, slot, 0,
                    MaxStackForPrediction) || changed;
                if (source.GetItem(command.Source.Slot) == null) return changed;
            }
        return changed;
    }

    private void RebuildPredictedInventory()
    {
        var copies = new Dictionary<ContainerAddress, ItemContainerModel>();
        foreach (ItemContainerModel authoritative in authoritativeContainers.Values)
            if (Containers.TryGet(authoritative.Address, out _))
                copies.Add(authoritative.Address, CopyForPrediction(authoritative));
        foreach (ContainerMoveCommand pending in pendingMoves)
            TryApplyPredictedMove(copies, pending);
        foreach (KeyValuePair<ContainerAddress, ItemContainerModel> entry in copies)
        {
            if (!Containers.TryGet(entry.Key, out ItemContainerModel visible)) continue;
            InventorySlotState[] before = ReferenceEquals(visible, playerInventory)
                ? new InventorySlotState[visible.SlotCount] : null;
            if (before != null)
                for (int slot = 0; slot < before.Length; slot++) before[slot] = visible.GetSlot(slot);
            visible.ApplyPrediction(authoritativeContainers[entry.Key].Revision, CopyItems(entry.Value));
            if (before != null)
                for (int slot = 0; slot < before.Length; slot++)
                    if (before[slot].ItemId != visible.GetSlot(slot).ItemId ||
                        before[slot].Count != visible.GetSlot(slot).Count)
                        SlotChanged?.Invoke(slot, visible.GetSlot(slot));
        }
    }

    private void SendNextContainerMove()
    {
        if (activeMoveRequestId != 0 || !IsReady) return;
        while (pendingMoves.Count > 0)
        {
            ContainerMoveCommand pending = pendingMoves[0];
            var copies = new Dictionary<ContainerAddress, ItemContainerModel>();
            foreach (ItemContainerModel authoritative in authoritativeContainers.Values)
                if (Containers.TryGet(authoritative.Address, out _))
                    copies.Add(authoritative.Address, CopyForPrediction(authoritative));
            if (!TryApplyPredictedMove(copies, pending))
            {
                pendingMoves.RemoveAt(0);
                RebuildPredictedInventory();
                continue;
            }
            ItemContainerModel source = authoritativeContainers[pending.Source.Container];
            ItemContainerModel destination = authoritativeContainers[pending.Destination.Container];
            var command = new ContainerMoveCommand(pending.Source, pending.Destination, pending.Count,
                source.Revision, destination.Revision, pending.Operation);
            activeMoveRequestId = network.SendContainerMove(command);
            if (activeMoveRequestId == 0)
            {
                pendingMoves.Clear();
                RebuildPredictedInventory();
            }
            return;
        }
    }

    private void OnContainerMoveApplied(uint requestId)
    {
        if (requestId != 0 && requestId == activeMoveRequestId) CompletePendingMove();
    }

    private void OnContainerMoveSendFailed(uint requestId)
    {
        if (requestId != 0 && requestId == activeMoveRequestId) CompletePendingMove();
    }

    private void CompletePendingMove()
    {
        if (pendingMoves.Count == 0) return;
        pendingMoves.RemoveAt(0);
        activeMoveRequestId = 0;
        RebuildPredictedInventory();
        SendNextContainerMove();
    }

    public SessionActionResult DropSelectedItem(DropSelectedItemCommand command)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendDropSelectedItem(command.DropAll);
        return SessionActionResult.Pending();
    }

    public SessionActionResult OpenContainer(ContainerAddress address)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        if (address.Equals(ContainerAddress.PlayerInventory)) return SessionActionResult.Applied();
        return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
    }

    public SessionActionResult OpenBlockContainer(BlockPosition position)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        network.SendOpenBlockContainer(position);
        return SessionActionResult.Pending();
    }

    public SessionActionResult CloseContainer(ContainerAddress address)
    {
        if (!IsReady) return SessionActionResult.Rejected(SessionRejectionReason.Disconnected);
        if (address.Equals(ContainerAddress.PlayerInventory)) return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        network.SendCloseContainer(address);
        if (address.Kind == ContainerKind.Furnace) furnaceRevisions.Remove(address.Id);
        if (Containers.Close(address)) ContainerClosed?.Invoke(address);
        authoritativeContainers.Remove(address);
        pendingMoves.Clear();
        activeMoveRequestId = 0;
        RebuildPredictedInventory();
        return SessionActionResult.Pending();
    }

    private void OnContainerClosed(ContainerAddress address)
    {
        if (address.Kind == ContainerKind.Furnace) furnaceRevisions.Remove(address.Id);
        if (Containers.Close(address)) ContainerClosed?.Invoke(address);
        authoritativeContainers.Remove(address);
        pendingMoves.Clear();
        activeMoveRequestId = 0;
        RebuildPredictedInventory();
    }

    private void OnFurnaceState(JsonWelcomePayload state)
    {
        if (state == null) return;
        // A server-side quarantine/destruction closes the container first.
        // Ignore delayed progress packets for that invalidated transport handle
        // instead of recreating stale furnace UI state.
        if (!Containers.TryGet(new ContainerAddress(ContainerKind.Furnace, state.containerId), out _)) return;
        if (furnaceRevisions.TryGetValue(state.containerId, out uint known) && state.revision < known) return;
        furnaceRevisions[state.containerId] = state.revision;
        FurnaceStateChanged?.Invoke(new FurnaceStateEvent(state.containerId, state.revision, state.burnRemainingMs, state.burnTotalMs,
            state.cookProgressMs, state.cookTotalMs));
    }

    private void OnDropSpawned(DropEntityPacket packet) => DropSpawned?.Invoke(new DropEntityEvent(
        packet.Id, packet.ItemId, packet.Count, new Float3(packet.Position.x, packet.Position.y, packet.Position.z),
        new Float3(packet.Velocity.x, packet.Velocity.y, packet.Velocity.z), packet.Resting, packet.HasMotion));
    private void OnDropMotion(DropMotionPacket[] packets)
    {
        foreach (var packet in packets)
            DropMotionChanged?.Invoke(new DropMotionEvent(packet.Id,
                new Float3(packet.Position.x, packet.Position.y, packet.Position.z),
                new Float3(packet.Velocity.x, packet.Velocity.y, packet.Velocity.z), packet.Resting));
    }
    private void OnDropRemoved(uint id) => DropRemoved?.Invoke(id);
    private void OnDropPickedUp(DropPickupPacket packet) => DropPickedUp?.Invoke(
        new DropPickupEvent(packet.PickerEntityId,
            new Float3(packet.Position.x, packet.Position.y, packet.Position.z)));
}
