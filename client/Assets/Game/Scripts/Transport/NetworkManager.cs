using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text;
using System.Runtime.InteropServices;
using NativeWebSocket;
using UnityEngine;
using UnityEngine.Networking;

public enum NetworkConnectionState
{
    Offline,
    Connecting,
    Connected,
    Joined,
    Synchronizing,
    Ready,
    Reconnecting,
    Disconnecting
}

public enum ConnectionStatusKind : byte
{
    Loading,
    Connecting,
    CheckingContent,
    Joining,
    Synchronizing,
    Ready,
    Reconnecting,
    Failed,
    Incompatible,
    Banned,
    AuthenticationFailed
}

public readonly struct ConnectionStatusInfo
{
    public readonly ConnectionStatusKind Kind;
    public readonly string Message;
    public readonly bool CanRetry;

    public ConnectionStatusInfo(ConnectionStatusKind kind, string message, bool canRetry)
    {
        Kind = kind;
        Message = message ?? string.Empty;
        CanRetry = canRetry;
    }

    public bool IsReady => Kind == ConnectionStatusKind.Ready;
}

public interface ILocalPlayerState
{
    Vector3 Position { get; }
    float Yaw { get; }
    float Pitch { get; }
    bool IsSprinting { get; }
    bool IsBreaking { get; }
    bool IsSwinging { get; }
}

public class NetworkManager : MonoBehaviour
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void VoxalonCommerceConfigure(string clusterId, string sessionApiUrl, string credential);
#endif
    [Serializable]
    private sealed class SessionRequest
    {
        public string serverId;
        public string clusterId;
        public string installationId;
        public string launchId;
        public string attemptId;
    }

#pragma warning disable CS0649 // JsonUtility populates these DTO fields through reflection.
    [Serializable]
    private sealed class SessionResponse
    {
        public string playerId;
        public string identityCredential;
        public string clusterId;
        public string sessionTicket;
        public string webSocketUrl;
        public long expiresAt;
    }
#pragma warning restore CS0649

    private const string IdentityCredentialPreferenceKey = "voxalon_identity_credential_v1";
    private PlatformServices productAnalyticsPlatform;
    public void ConfigureProductAnalytics(PlatformServices platform) => productAnalyticsPlatform = platform;
    public void TrackProductEvent(string name, string detail = null) => productAnalyticsPlatform?.TrackProductEvent(name, detail);
    [SerializeField] private string serverUrl = "";
    [SerializeField] private float pingIntervalSeconds = 5f;
    [SerializeField, Min(5f)] private float pongTimeoutSeconds = 20f;
    // Matches the server replication tick while leaving server-side anti-flood headroom.
    [SerializeField, Range(1f, 30f)] private float transformSendRate = 20f;
    [SerializeField, Range(1, 16)] private int maximumConcurrentChunkRequests = 6;
    [SerializeField, Min(1f)] private float chunkRequestTimeoutSeconds = 5f;
    public const float AutomaticReconnectIntervalSeconds = 5f;

    public event Action<PlayerStatePacket> PlayerStateReceived;
    public event Action<uint> PlayerDespawnReceived;
    public event Action<BlockChangedPacket> BlockChangedReceived;
    public event Action<ChunkSnapshotPacket> ChunkSnapshotReceived;
    public event Action<JsonWelcomePayload> InventorySnapshotReceived;
    public event Action<ContainerSlotChangedPacket> ContainerSlotChangedReceived;
    public event Action<ContainerSnapshotPacket> ContainerSnapshotReceived;
    public event Action<ContainerAddress> ContainerClosedReceived;
    public event Action<JsonWelcomePayload> FurnaceStateReceived;
    public event Action<NetworkConnectionState> ConnectionStateChanged;
    public event Action<ConnectionStatusInfo> ConnectionStatusChanged;
    public event Action<bool> SessionReadyChanged;
    // Transport-only signal: session adapters decide which local intents must be cancelled.
    public event Action SessionInterrupted;
    public event Action<JsonNetworkResponse> ServerErrorReceived;
    public event Action<uint> ContainerMoveAppliedReceived;
    public event Action<uint> ContainerMoveSendFailed;
    public event Action<JsonWelcomePayload> ServerUiManifestReceived;
    public event Action<JsonWelcomePayload> ServerUiStateReceived;
    public event Action<JsonWelcomePayload> ServerUiPatchReceived;
    public event Action<JsonWelcomePayload> TutorialPackReceived;
    public event Action<string, string> ShopActionConfirmed;
    public event Action RegionCreatedReceived;
    public event Action<JsonWelcomePayload> RegionCreatedAtReceived;
    public event Action<JsonWelcomePayload> RegionRulesReceived;
    public event Action<JsonWelcomePayload> ChatMessageReceived;
    public event Action<JsonChatMessage[]> ChatHistoryReceived;
    public event Action<JsonWelcomePayload> PlayerListReceived;
    public event Action<EntityDamagedPacket> EntityDamagedReceived;
    public event Action<EntityRespawnedPacket> EntityRespawnedReceived;
    public event Action<AuthoritativePositionPacket> AuthoritativePositionReceived;
    public event Action<EntityEquipmentPacket> EntityEquipmentReceived;
    public event Action<EntityHealthPacket> EntityHealthReceived;
    public event Action<SaturationStatePacket> SaturationStateReceived;
    public event Action<DropEntityPacket> DropSpawnedReceived;
    public event Action<uint> DropDespawnedReceived;
    public event Action<DropPickupPacket> DropPickedUpReceived;
    public event Action<DropMotionPacket[]> DropMotionReceived;
    public event Action<JsonWelcomePayload> DynamiteStateReceived;
    public event Action<JsonWelcomePayload> DynamiteExplodedReceived;
    public event Action<JsonWelcomePayload> EventUiStateReceived;
    public event Action<JsonWelcomePayload> WorldDisplaySnapshotReceived;
    public event Action<JsonWelcomePayload> WorldDisplayUpsertReceived;
    public event Action<JsonWelcomePayload> WorldDisplayRemoveReceived;
    public event Action<int, int, uint> ChunkRequestSent;
    public event Action<int, int, uint> ChunkReleaseSent;
    public event Action<JsonWelcomePayload> AdOfferReceived;
    public uint LocalEntityId => localEntityId;
    public bool IsSessionReady => sessionReady;
    public string TutorialServerKey => selectedClusterId + "/" +
        (string.IsNullOrWhiteSpace(selectedServerId) ? serverUrl : selectedServerId);
    public string TutorialPlayerKey => activePlayerId;
    public int MaximumConcurrentChunkRequests => maximumConcurrentChunkRequests;
    public float ChunkRequestTimeoutSeconds => chunkRequestTimeoutSeconds;
    public bool CanSendChunkRequests => isJoined && websocket != null && websocket.State == WebSocketState.Open;
    public NetworkConnectionState ConnectionState { get; private set; } = NetworkConnectionState.Offline;
    public ConnectionStatusInfo ConnectionStatus { get; private set; } = new ConnectionStatusInfo(
        ConnectionStatusKind.Loading, "Загружаем игру…", false);

    private WebSocket websocket;
    private uint sequence;
    private bool isJoined;
    private bool contentValidated;
    private uint localEntityId;
    private readonly SessionReadinessTracker readiness = new SessionReadinessTracker();
    private bool sessionReady;
    private uint clientTick;
    private float transformSendTimer;
    private Vector3 lastSentPosition;
    private Vector3 lastSentVelocity;
    private float lastSentYaw;
    private float lastSentPitch;
    private byte lastSentFlags;
    private bool hasSentTransform;
    private double lastTransformSentAt;
    private double lastPongReceivedAt;
    private bool hasLoggedFirstPlayerState;
    private bool lifecycleStarted;
    private bool stopping;
    private Coroutine reconnectRoutine;
    private bool connectionAttemptInProgress;
    private ILocalPlayerState localPlayer;
    private bool applicationInterrupted;
    private bool applicationHasFocus = true;
    private bool applicationIsPaused;
    private bool applicationBackgrounded;
    private bool adPlaybackActive;
    private bool terminalConnectionFailure;
    private string selectedServerId = "";
    private string selectedClusterId = "local";
    private string sessionApiUrl = "";
    private string activeSessionTicket = "";
    private string activePlayerId = "";
    private readonly Dictionary<uint, PendingShopAction> pendingShopActions = new Dictionary<uint, PendingShopAction>();
    private readonly struct PendingShopAction
    {
        public readonly string WindowId;
        public readonly string ListingId;
        public PendingShopAction(string windowId, string listingId)
        { WindowId = windowId; ListingId = listingId; }
    }
    private Crafting crafting;
    private bool serverRecipeCatalogRequired;
    private bool recipeCatalogReceived;
    private ClientPerformanceDiagnostics diagnostics;

    public void ConfigureLocalPlayer(ILocalPlayerState playerState) =>
        localPlayer = playerState ?? throw new ArgumentNullException(nameof(playerState));

    public void ConfigureCrafting(Crafting craftingController) =>
        crafting = craftingController ?? throw new ArgumentNullException(nameof(craftingController));

    public bool ConfigureServerEndpoint(string endpoint, string serverId = "", string selectedSessionApiUrl = "",
        string clusterId = "local")
    {
        if (lifecycleStarted || !IsSupportedServerEndpoint(endpoint)) return false;
        string normalizedClusterId;
        try { normalizedClusterId = NormalizeClusterId(clusterId); }
        catch (ArgumentException) { return false; }
        serverUrl = endpoint.Trim();
        selectedServerId = serverId?.Trim() ?? string.Empty;
        sessionApiUrl = selectedSessionApiUrl?.Trim() ?? string.Empty;
        selectedClusterId = normalizedClusterId;
        return true;
    }

    public static bool IsSupportedServerEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri parsed)) return false;
        return parsed.IsLoopback && (parsed.Scheme == "ws" || parsed.Scheme == "wss");
    }

    private void Awake()
    {
        if (!TryGetComponent(out diagnostics))
            diagnostics = gameObject.AddComponent<ClientPerformanceDiagnostics>();
    }

    public void BeginSession()
    {
        Application.runInBackground = ProductSettings.KeepOnlineConnectionInBackground;

        if (lifecycleStarted)
            return;
        lifecycleStarted = true;
        stopping = false;
        terminalConnectionFailure = false;

        _ = ConnectAsync(false);
    }

    private async Task ConnectAsync(bool isReconnect)
    {
        if (stopping || !lifecycleStarted || connectionAttemptInProgress)
            return;

        connectionAttemptInProgress = true;
        if (isReconnect) productAnalyticsPlatform?.BeginAnalyticsAttempt();
        else productAnalyticsPlatform?.EnsureAnalyticsAttempt();

        serverRecipeCatalogRequired = false;
        recipeCatalogReceived = false;

        SetConnectionState(isReconnect ? NetworkConnectionState.Reconnecting : NetworkConnectionState.Connecting);
        SetConnectionStatus(isReconnect ? ConnectionStatusKind.Reconnecting : ConnectionStatusKind.Connecting,
            isReconnect ? "Переподключаемся к серверу…" : "Подключаемся к серверу…", false);
        contentValidated = false;
        isJoined = false;
        ResetSessionReadiness();
        if (!string.IsNullOrEmpty(sessionApiUrl))
        {
            try
            {
                TrackProductEvent("session_ticket_started");
                SessionResponse session = await RequestSessionAsync();
                TrackProductEvent("session_ticket_ok");
                if (stopping || !lifecycleStarted || applicationInterrupted)
                {
                    connectionAttemptInProgress = false;
                    return;
                }
                activeSessionTicket = session.sessionTicket;
                if (!(ClientEntryProfileSettings.Current != ClientEntryProfile.PublicBuild &&
                      selectedServerId == "local-docker") &&
                    !string.IsNullOrWhiteSpace(session.webSocketUrl) && IsSupportedServerEndpoint(session.webSocketUrl))
                    serverUrl = session.webSocketUrl;
            }
            catch (Exception exception)
            {
                TrackProductEvent("session_ticket_failed", exception is OperationCanceledException
                    ? "cancelled" : exception.Message.StartsWith("HTTP ", StringComparison.Ordinal)
                        ? "http_error" : "request_error");
                Debug.LogWarning($"Session ticket request failed: {exception.Message}");
                SetTerminalConnectionFailure(ConnectionStatusKind.AuthenticationFailed,
                    "Не удалось создать игровую сессию");
                return;
            }
        }
        else activeSessionTicket = string.Empty;
        string resolvedServerUrl = ResolveServerUrl(serverUrl, Application.absoluteURL);
#if UNITY_EDITOR
        // Native Editor clients do not receive a browser Origin automatically. Use the
        // controlled standalone origin that production currently permits for smoke tests.
        WebSocket candidate = new WebSocket(resolvedServerUrl,
            new System.Collections.Generic.Dictionary<string, string>
            {
                ["Origin"] = "http://localhost:8080"
            });
#else
        WebSocket candidate = new WebSocket(resolvedServerUrl);
#endif
        websocket = candidate;
        TrackProductEvent("ws_connect_started");

        candidate.OnOpen += () => OnOpen(candidate);
        candidate.OnMessage += data => { if (ReferenceEquals(websocket, candidate)) OnMessage(data); };
        candidate.OnError += error =>
        {
            if (!ReferenceEquals(websocket, candidate)) return;
            Debug.LogError($"WebSocket error: {error}");
            TrackProductEvent("connection_failed", "socket_error");
            if (stopping || terminalConnectionFailure) return;
            if (sessionReady) TrackProductEvent("connection_lost");
            ResetSessionReadiness();
            connectionAttemptInProgress = false;
            websocket = null;
            ScheduleReconnect();
            _ = candidate.Close();
        };
        candidate.OnClose += code =>
        {
            if (!ReferenceEquals(websocket, candidate)) return;
            isJoined = false;
            if (sessionReady) TrackProductEvent("connection_lost");
            ResetSessionReadiness();
            Debug.Log($"WebSocket closed: {code}");
            if (stopping || !lifecycleStarted)
            {
                connectionAttemptInProgress = false;
                SetConnectionState(NetworkConnectionState.Offline);
                SetConnectionStatus(ConnectionStatusKind.Loading, "Игра остановлена", false);
            }
            else
            {
                connectionAttemptInProgress = false;
                ScheduleReconnect();
            }
        };

        try
        {
            await candidate.Connect();
        }
        catch (Exception exception)
        {
            if (!ReferenceEquals(websocket, candidate) || stopping)
                return;
            Debug.LogWarning($"WebSocket connection failed: {exception.Message}");
            TrackProductEvent("connection_failed", "connect_error");
            connectionAttemptInProgress = false;
            websocket = null;
            ScheduleReconnect();
            _ = candidate.Close();
        }
    }

    private void Update()
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        if (applicationBackgrounded && ProductSettings.KeepOnlineConnectionInBackground)
            return;

        if (!adPlaybackActive && Time.realtimeSinceStartupAsDouble - lastPongReceivedAt > pongTimeoutSeconds)
        {
            Debug.LogWarning("WebSocket heartbeat timed out; reconnecting");
            InterruptAndCloseStaleSocket();
            return;
        }

        if (!IsSessionReady)
            return;

        if (adPlaybackActive)
            return;

        transformSendTimer += Time.unscaledDeltaTime;
        float interval = 1f / transformSendRate;
        if (transformSendTimer < interval)
            return;

        transformSendTimer %= interval;
        SendPlayerTransform();
    }

    private async void OnOpen(WebSocket openedSocket)
    {
        if (!ReferenceEquals(websocket, openedSocket) || stopping)
            return;
        SetConnectionState(NetworkConnectionState.Connected);
        SetConnectionStatus(ConnectionStatusKind.Joining, "Входим в мир…", false);
        Debug.Log("WebSocket connected");
        TrackProductEvent("ws_connected");

        try
        {
            string guestPlayerId = ClientCloudPlayerPrefs.GetString("network_guest_player_id", string.Empty);
            string guestToken = ClientCloudPlayerPrefs.GetString("network_guest_token", string.Empty);
            await openedSocket.SendText(NetworkProtocol.CreateJoinJson(guestPlayerId, guestToken, NextSequence(),
                activeSessionTicket, ServerCompatibility.ClientVersion,
                Application.platform == RuntimePlatform.WebGLPlayer ? "webgl" : Application.platform.ToString().ToLowerInvariant(),
                SystemInfo.deviceType.ToString().ToLowerInvariant(),
                Application.systemLanguage.ToString().ToLowerInvariant()));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (ReferenceEquals(websocket, openedSocket))
            {
                websocket = null;
                connectionAttemptInProgress = false;
                ScheduleReconnect();
                _ = openedSocket.Close();
            }
        }
    }

    private async Task<SessionResponse> RequestSessionAsync()
    {
        string json = JsonUtility.ToJson(new SessionRequest { serverId = selectedServerId,
            clusterId = selectedClusterId,
            installationId = productAnalyticsPlatform?.AnalyticsInstallationId,
            launchId = productAnalyticsPlatform?.AnalyticsLaunchId,
            attemptId = productAnalyticsPlatform?.AnalyticsAttemptId });
        using var request = new UnityWebRequest(sessionApiUrl, UnityWebRequest.kHttpVerbPOST);
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        string credential = StoredIdentityCredential(selectedClusterId);
        if (!string.IsNullOrEmpty(credential)) request.SetRequestHeader("Authorization", $"Bearer {credential}");
        UnityWebRequestAsyncOperation operation = request.SendWebRequest();
        while (!operation.isDone)
        {
            if (stopping || !lifecycleStarted)
            {
                request.Abort();
                throw new OperationCanceledException();
            }
            await Task.Yield();
        }
        if (request.result != UnityWebRequest.Result.Success)
            throw new InvalidOperationException($"HTTP {(long)request.responseCode}: {request.downloadHandler.text}");
        SessionResponse response = JsonUtility.FromJson<SessionResponse>(request.downloadHandler.text);
        if (response == null || string.IsNullOrWhiteSpace(response.sessionTicket))
            throw new InvalidOperationException("Identity service returned no session ticket");
        if (!string.Equals(NormalizeClusterId(response.clusterId), selectedClusterId, StringComparison.Ordinal))
            throw new InvalidOperationException("Identity service returned a ticket for another cluster");
        if (!string.IsNullOrWhiteSpace(response.identityCredential))
        {
            StoreIdentityCredential(selectedClusterId, response.identityCredential);
#if UNITY_WEBGL && !UNITY_EDITOR
            VoxalonCommerceConfigure(selectedClusterId, sessionApiUrl, response.identityCredential);
#endif
        }
        return response;
    }

    public static string ClusterCredentialPreferenceKey(string clusterId) =>
        $"{IdentityCredentialPreferenceKey}:{NormalizeClusterId(clusterId)}";

    public static string StoredIdentityCredential(string clusterId)
    {
        string credential = ClientCloudPlayerPrefs.GetString(ClusterCredentialPreferenceKey(clusterId), string.Empty);
        // Older clients stored one credential before cluster-specific keys existed.
        return string.IsNullOrEmpty(credential)
            ? ClientCloudPlayerPrefs.GetString(IdentityCredentialPreferenceKey, string.Empty)
            : credential;
    }

    public static void StoreIdentityCredential(string clusterId, string credential)
    {
        ClientCloudPlayerPrefs.SetString(ClusterCredentialPreferenceKey(clusterId), credential);
        ClientCloudPlayerPrefs.Save();
    }

    private static string NormalizeClusterId(string clusterId)
    {
        string value = string.IsNullOrWhiteSpace(clusterId) ? "local" : clusterId.Trim().ToLowerInvariant();
        if (value.Length < 2 || value.Length > 63) throw new ArgumentException("Invalid cluster id", nameof(clusterId));
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if ((character >= 'a' && character <= 'z') || (character >= '0' && character <= '9') ||
                (character == '-' && index > 0)) continue;
            throw new ArgumentException("Invalid cluster id", nameof(clusterId));
        }
        return value;
    }

    private void OnMessage(byte[] data)
    {
        using (ClientPerformanceDiagnostics.NetworkMessage.Auto())
        {
        if (NetworkProtocol.IsJson(data))
        {
            HandleJson(NetworkProtocol.DecodeJson(data));
            return;
        }

        if (!NetworkProtocol.TryReadHeader(data, out BinaryPacketHeader header) ||
            header.Version != NetworkProtocol.Version)
        {
            Debug.LogWarning("Received an invalid network packet");
            return;
        }

        if (header.Opcode == BinaryOpcode.Pong &&
            NetworkProtocol.TryReadPingTime(data, out double sentAt))
        {
            lastPongReceivedAt = Time.realtimeSinceStartupAsDouble;
            double latency = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sentAt;
            Debug.Log($"Network latency: {latency:0} ms");
        }
        else if (header.Opcode == BinaryOpcode.PlayerState &&
                 NetworkProtocol.TryReadPlayerState(data, out PlayerStatePacket state))
        {
            if (!hasLoggedFirstPlayerState)
            {
                hasLoggedFirstPlayerState = true;
                Debug.Log($"First PlayerState received: entity={state.EntityId}, local={localEntityId}, position={state.Position}");
            }
            ClientPerformanceDiagnostics.RecordPlayerStates(1);
            using (ClientPerformanceDiagnostics.PlayerStateDispatch.Auto())
                PlayerStateReceived?.Invoke(state);
            readiness.RecordPose(state.EntityId);
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.PlayerDespawn &&
                 NetworkProtocol.TryReadPlayerDespawn(data, out uint entityId))
        {
            PlayerDespawnReceived?.Invoke(entityId);
        }
        else if (header.Opcode == BinaryOpcode.PlayerStateBatch &&
                 NetworkProtocol.TryReadPlayerStateBatch(data, out PlayerStatePacket[] states))
        {
            ClientPerformanceDiagnostics.RecordPlayerStates(states.Length);
            using (ClientPerformanceDiagnostics.PlayerStateDispatch.Auto())
            {
            foreach (PlayerStatePacket batchState in states)
            {
                if (!hasLoggedFirstPlayerState)
                {
                    hasLoggedFirstPlayerState = true;
                    Debug.Log($"First PlayerState received: entity={batchState.EntityId}, local={localEntityId}, position={batchState.Position}");
                }
                PlayerStateReceived?.Invoke(batchState);
                readiness.RecordPose(batchState.EntityId);
            }
            }
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.BlockChanged &&
                 NetworkProtocol.TryReadBlockChanged(data, out BlockChangedPacket change))
        {
            using (ClientPerformanceDiagnostics.BlockChangeDispatch.Auto())
                BlockChangedReceived?.Invoke(change);
        }
        else if (header.Opcode == BinaryOpcode.BlockChangedBatch &&
                 NetworkProtocol.TryReadBlockChangedBatch(data, out BlockChangedPacket[] changes))
        {
            using (ClientPerformanceDiagnostics.BlockChangeDispatch.Auto())
            {
            foreach (BlockChangedPacket batchChange in changes)
                BlockChangedReceived?.Invoke(batchChange);
            }
        }
        else if (header.Opcode == BinaryOpcode.ChunkSnapshot &&
                 NetworkProtocol.TryReadChunkSnapshot(data, out ChunkSnapshotPacket snapshot))
        {
            ClientPerformanceDiagnostics.RecordChunkSnapshotBytes(data.Length);
            ChunkSnapshotReceived?.Invoke(snapshot);
        }
        else if (header.Opcode == BinaryOpcode.ContainerSlotChanged &&
                 NetworkProtocol.TryReadContainerSlotChanged(data, out ContainerSlotChangedPacket containerChange))
        {
            ContainerSlotChangedReceived?.Invoke(containerChange);
        }
        else if (header.Opcode == BinaryOpcode.ContainerSnapshot &&
                 NetworkProtocol.TryReadContainerSnapshot(data, out ContainerSnapshotPacket containerSnapshot))
        {
            ContainerSnapshotReceived?.Invoke(containerSnapshot);
            if (containerSnapshot.Container.Equals(ContainerAddress.PlayerInventory))
            {
                readiness.RecordInventory();
                UpdateSessionReadiness();
            }
        }
        else if (header.Opcode == BinaryOpcode.EntityDamaged &&
                 NetworkProtocol.TryReadEntityDamaged(data, out EntityDamagedPacket damaged))
        {
            EntityDamagedReceived?.Invoke(damaged);
            readiness.RecordLife(damaged.TargetId);
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.EntityRespawned && NetworkProtocol.TryReadEntityRespawned(data, out EntityRespawnedPacket respawned))
        {
            EntityRespawnedReceived?.Invoke(respawned);
            readiness.RecordPose(respawned.EntityId);
            readiness.RecordLife(respawned.EntityId);
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.AuthoritativePosition &&
                 NetworkProtocol.TryReadAuthoritativePosition(data, out AuthoritativePositionPacket position))
        {
            AuthoritativePositionReceived?.Invoke(position);
            if (position.EntityId == localEntityId)
            {
                // Rebase transport tracking after a server correction. Otherwise
                // the next velocity is calculated from the rejected client pose,
                // and the client may remain stuck in a correction/rejection loop.
                lastSentPosition = position.Position;
                lastSentVelocity = Vector3.zero;
                lastTransformSentAt = Time.realtimeSinceStartupAsDouble;
                hasSentTransform = false;
                transformSendTimer = 1f / transformSendRate;
            }
            readiness.RecordPose(position.EntityId);
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.EntityEquipment && NetworkProtocol.TryReadEntityEquipment(data, out EntityEquipmentPacket equipment))
        {
            EntityEquipmentReceived?.Invoke(equipment);
            readiness.RecordEquipment(equipment.EntityId);
            UpdateSessionReadiness();
        }
        else if (header.Opcode == BinaryOpcode.EntityHealth && NetworkProtocol.TryReadEntityHealth(data, out EntityHealthPacket health))
            EntityHealthReceived?.Invoke(health);
        else if (header.Opcode == BinaryOpcode.SaturationState && NetworkProtocol.TryReadSaturationState(data, out SaturationStatePacket saturation))
            SaturationStateReceived?.Invoke(saturation);
        else if (header.Opcode == BinaryOpcode.DropSpawned && NetworkProtocol.TryReadDropSpawned(data, out DropEntityPacket drop))
            DropSpawnedReceived?.Invoke(drop);
        else if (header.Opcode == BinaryOpcode.DropDespawned && NetworkProtocol.TryReadDropDespawned(data, out uint dropId))
            DropDespawnedReceived?.Invoke(dropId);
        else if (header.Opcode == BinaryOpcode.DropPickedUp && NetworkProtocol.TryReadDropPickedUp(data, out DropPickupPacket pickup))
            DropPickedUpReceived?.Invoke(pickup);
        else if (header.Opcode == BinaryOpcode.DropMotionBatch && NetworkProtocol.TryReadDropMotionBatch(data, out DropMotionPacket[] motions))
            DropMotionReceived?.Invoke(motions);
        else if (header.Opcode == BinaryOpcode.DropChangeBatch && NetworkProtocol.TryReadDropChangeBatch(data, out DropChangePacket[] dropChanges))
        {
            foreach (DropChangePacket dropChange in dropChanges)
            {
                if (dropChange.Removed) DropDespawnedReceived?.Invoke(dropChange.Id);
                else DropSpawnedReceived?.Invoke(dropChange.Drop);
            }
        }
        }
    }

    private void HandleJson(JsonNetworkResponse message)
    {
        if (message == null || message.v != NetworkProtocol.Version)
            return;

        switch (message.type)
        {
            case "gameplay_ready":
                // The server may acknowledge the readiness notification; local readiness is already committed.
                break;
            case "content_manifest":
                SetConnectionStatus(ConnectionStatusKind.CheckingContent, "Проверяем содержимое игры…", false);
                serverRecipeCatalogRequired = !string.IsNullOrWhiteSpace(message.payload?.baseSha256);
                string serverContentHash = serverRecipeCatalogRequired
                    ? message.payload.baseSha256
                    : message.payload?.sha256;
                string clientContentHash = serverRecipeCatalogRequired ? ContentCatalog.BaseHash : ContentCatalog.Hash;
                contentValidated = !string.IsNullOrWhiteSpace(serverContentHash) &&
                                   string.Equals(serverContentHash, clientContentHash, StringComparison.OrdinalIgnoreCase);
                if (!contentValidated)
                {
                    Debug.LogError($"Content catalog mismatch. Server={serverContentHash}, client={clientContentHash}");
                    SetTerminalConnectionFailure(ConnectionStatusKind.Incompatible,
                        "Версия игры не совпадает с версией сервера");
                    _ = websocket?.Close();
                }
                else
                    Debug.Log($"Content catalog validated: {message.payload.id} {message.payload.version}");
                break;
            case "recipe_catalog":
                if (!contentValidated || crafting == null || message.payload?.recipes == null)
                {
                    RejectRecipeCatalog("Server recipe catalog arrived before content validation or is missing");
                    return;
                }
                try
                {
                    crafting.ReplaceServerRecipes(ConvertRecipeCatalog(message.payload.recipes));
                    recipeCatalogReceived = true;
                }
                catch (Exception exception)
                {
                    RejectRecipeCatalog("Invalid server recipe catalog: " + exception.Message);
                }
                break;
            case "welcome":
                if (!contentValidated)
                {
                    Debug.LogError("Join rejected locally because the content catalog was not validated");
                    SetTerminalConnectionFailure(ConnectionStatusKind.Incompatible,
                        "Версия игры не совпадает с версией сервера");
                    return;
                }
                if (serverRecipeCatalogRequired && !recipeCatalogReceived)
                {
                    RejectRecipeCatalog("Server did not provide its recipe catalog");
                    return;
                }
                if (!serverRecipeCatalogRequired && !recipeCatalogReceived)
                    crafting?.LoadBundledRecipes();
                if (!NetworkProtocol.SupportsRequirements(SessionCapabilities.Client, message.payload?.requirements))
                {
                    Debug.LogError("Join rejected locally because server requirements are not supported");
                    SetTerminalConnectionFailure(ConnectionStatusKind.Incompatible,
                        "Сервер требует более новую версию игры");
                    _ = websocket?.Close();
                    return;
                }
                isJoined = true;
                activePlayerId = message.payload?.playerId ?? string.Empty;
                localEntityId = message.payload?.entityId ?? 0;
                readiness.Begin(localEntityId);
                SetConnectionState(NetworkConnectionState.Synchronizing);
                SetConnectionStatus(ConnectionStatusKind.Synchronizing, "Синхронизируем мир и инвентарь…", false);
                lastSentPosition = localPlayer?.Position ?? transform.position;
                lastSentVelocity = Vector3.zero;
                hasSentTransform = false;
                transformSendTimer = 1f / transformSendRate;
                lastTransformSentAt = Time.realtimeSinceStartupAsDouble;
                lastPongReceivedAt = Time.realtimeSinceStartupAsDouble;
                if (!string.IsNullOrEmpty(message.payload?.playerId) && !string.IsNullOrEmpty(message.payload?.guestToken))
                {
                    ClientCloudPlayerPrefs.SetString("network_guest_player_id", message.payload.playerId);
                    ClientCloudPlayerPrefs.SetString("network_guest_token", message.payload.guestToken);
                    ClientCloudPlayerPrefs.Save();
                }
                InvokeRepeating(nameof(SendPing), 0f, pingIntervalSeconds);
                Debug.Log($"Joined server as player {message.payload?.playerId}, entity={localEntityId}");
                break;
            case "error":
                if (string.Equals(message.payload?.message, "Unknown JSON message: gameplay_ready", StringComparison.Ordinal))
                    break; // Older servers do not support this optional readiness hint.
                pendingShopActions.Remove(message.requestId);
                string errorCode = message.payload != null && !string.IsNullOrEmpty(message.payload.code)
                    ? $" [{message.payload.code}]"
                    : string.Empty;
                string opcode = message.payload != null && message.payload.opcode > 0
                    ? $" opcode={message.payload.opcode}"
                    : string.Empty;
                Debug.LogError($"Server error{errorCode}:{opcode} {message.payload?.message}");
                UpdateConnectionStatusForServerError(message.payload);
                ServerErrorReceived?.Invoke(message);
                break;
            case "container_move_applied":
                ContainerMoveAppliedReceived?.Invoke(message.requestId);
                break;
            case "ui_manifest":
                ServerUiManifestReceived?.Invoke(message.payload);
                break;
            case "ui_state":
                ServerUiStateReceived?.Invoke(message.payload);
                if (pendingShopActions.TryGetValue(message.requestId, out PendingShopAction confirmed))
                {
                    pendingShopActions.Remove(message.requestId);
                    ShopActionConfirmed?.Invoke(confirmed.WindowId, confirmed.ListingId);
                }
                break;
            case "ui_patch":
                ServerUiPatchReceived?.Invoke(message.payload);
                if (pendingShopActions.TryGetValue(message.requestId, out PendingShopAction patchedAction))
                {
                    pendingShopActions.Remove(message.requestId);
                    ShopActionConfirmed?.Invoke(patchedAction.WindowId, patchedAction.ListingId);
                }
                break;
            case "tutorial_pack":
                TutorialPackReceived?.Invoke(message.payload);
                break;
            case "region_created":
                RegionCreatedReceived?.Invoke();
                RegionCreatedAtReceived?.Invoke(message.payload);
                break;
            case "region_rules":
                RegionRulesReceived?.Invoke(message.payload);
                break;
            case "chat_message":
                ChatMessageReceived?.Invoke(message.payload);
                break;
            case "dynamite_state":
                DynamiteStateReceived?.Invoke(message.payload);
                break;
            case "dynamite_exploded":
                DynamiteExplodedReceived?.Invoke(message.payload);
                break;
            case "event_ui_state":
                EventUiStateReceived?.Invoke(message.payload);
                break;
            case "world_display_snapshot":
                WorldDisplaySnapshotReceived?.Invoke(message.payload);
                break;
            case "world_display_upsert":
                WorldDisplayUpsertReceived?.Invoke(message.payload);
                break;
            case "world_display_remove":
                WorldDisplayRemoveReceived?.Invoke(message.payload);
                break;
            case "ad_offer":
                AdOfferReceived?.Invoke(message.payload);
                break;
            case "chat_history":
                ChatHistoryReceived?.Invoke(message.payload?.messages ?? Array.Empty<JsonChatMessage>());
                break;
            case "player_list":
                PlayerListReceived?.Invoke(message.payload);
                break;
            case "inventory_snapshot":
                InventorySnapshotReceived?.Invoke(message.payload);
                readiness.RecordInventory();
                UpdateSessionReadiness();
                break;
            case "container_closed":
                if (message.payload != null && message.payload.containerKind > 0)
                    ContainerClosedReceived?.Invoke(new ContainerAddress(
                        (ContainerKind)message.payload.containerKind, message.payload.containerId));
                break;
            case "furnace_state":
                FurnaceStateReceived?.Invoke(message.payload);
                break;
        }
    }

    private async void SendPlayerTransform()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = Math.Max(now - lastTransformSentAt, 0.001);
        Vector3 position = localPlayer?.Position ?? transform.position;
        Vector3 velocity = (position - lastSentPosition) / (float)elapsed;
        float yaw = localPlayer?.Yaw ?? transform.eulerAngles.y;
        float pitch = localPlayer?.Pitch ?? 0f;
        byte flags = 0;
        if (localPlayer?.IsSprinting == true) flags |= PlayerPoseFlags.Sprinting;
        if (localPlayer?.IsBreaking == true) flags |= PlayerPoseFlags.Breaking;
        if (localPlayer?.IsSwinging == true) flags |= PlayerPoseFlags.Swinging;

        bool changed = !hasSentTransform ||
                       (position - lastSentPosition).sqrMagnitude > 0.0001f ||
                       (velocity - lastSentVelocity).sqrMagnitude > 0.0001f ||
                       Mathf.Abs(Mathf.DeltaAngle(yaw, lastSentYaw)) > 0.1f ||
                       Mathf.Abs(Mathf.DeltaAngle(pitch, lastSentPitch)) > 0.1f ||
                       flags != lastSentFlags;
        if (!changed)
            return;

        lastSentPosition = position;
        lastSentVelocity = velocity;
        lastSentYaw = yaw;
        lastSentPitch = pitch;
        lastSentFlags = flags;
        hasSentTransform = true;
        lastTransformSentAt = now;
        clientTick++;

        try
        {
            await websocket.Send(NetworkProtocol.CreatePlayerTransform(
                NextSequence(), clientTick, position, velocity, yaw, pitch, flags));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private async void SendPing()
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        try
        {
            double now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await websocket.Send(NetworkProtocol.CreatePing(NextSequence(), now));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private uint NextSequence()
    {
        sequence++;
        return sequence;
    }

    public void SetAdPlaybackActive(bool active)
    {
        adPlaybackActive = active;
        lastPongReceivedAt = Time.realtimeSinceStartupAsDouble;
    }

    public async void SendAdMessage(string type, string id, string placementId = null, string result = null)
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateAdJson(type, id, placementId, result, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendUiOpened(string windowId, string openId)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateUiOpenedJson(windowId, openId, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendStartBreaking(BlockPosition position)
    {
        await SendBreakingPacket(BinaryOpcode.StartBreaking, position);
    }

    public async void SendCancelBreaking(BlockPosition position)
    {
        await SendBreakingPacket(BinaryOpcode.CancelBreaking, position);
    }

    public uint SendCompleteBreaking(BlockPosition position)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return 0;
        uint requestId = NextSequence();
        _ = SendBreakingPacket(BinaryOpcode.CompleteBreaking, position, requestId);
        return requestId;
    }

    public async void SendPlaceBlock(BlockPosition position, ushort voxel)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        try
        {
            await websocket.Send(NetworkProtocol.CreateBlockChangePacket(
                BinaryOpcode.PlaceBlock, NextSequence(), position, voxel));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public async void SendUseDynamite(BlockPosition position)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.Send(NetworkProtocol.CreateUseDynamite(NextSequence(), position)); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendAttackEntity(uint entityId)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.Send(NetworkProtocol.CreateAttackEntity(NextSequence(), entityId)); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendFoodUse(BinaryOpcode opcode, ushort itemId = 0)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.Send(NetworkProtocol.CreateFoodUse(opcode, NextSequence(), itemId)); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendCraftItem(string recipeId, ushort count, string station)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open ||
            string.IsNullOrWhiteSpace(recipeId) || count == 0)
            return;
        try { await websocket.SendText(NetworkProtocol.CreateCraftJson(recipeId, count, station, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendServerUiAction(string windowId, uint revision, string actionId, string selection)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open ||
            string.IsNullOrWhiteSpace(windowId) || string.IsNullOrWhiteSpace(actionId)) return;
        try
        {
            uint requestId = NextSequence();
            if (windowId == "shop.buy" || windowId == "shop.sell" || windowId == "spawn.trader")
                pendingShopActions[requestId] = new PendingShopAction(windowId, selection);
            await websocket.SendText(NetworkProtocol.CreateServerUiActionJson(
                windowId, revision, actionId, selection, requestId));
        }
        catch (Exception exception) { pendingShopActions.Clear(); Debug.LogException(exception); }
    }

    public async void RequestServerUiResync()
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateServerUiResyncJson(NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void RequestTutorialPack()
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateTutorialPackRequestJson(NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendChat(string text)
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open || string.IsNullOrWhiteSpace(text)) return;
        try { await websocket.SendText(NetworkProtocol.CreateChatJson(text.Trim(), NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void RequestPlayerList()
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreatePlayerListJson(NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendSelectedHotbarSlot(int slot)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open || slot < 0 || slot > 5)
            return;
        try
        {
            await websocket.Send(NetworkProtocol.CreateSelectHotbarSlot(NextSequence(), (byte)slot));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public async void SendDropSelectedItem(bool dropAll)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.Send(NetworkProtocol.CreateDropSelectedItem(NextSequence(), dropAll)); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public uint SendContainerMove(ContainerMoveCommand command)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return 0;
        uint requestId = NextSequence();
        SendContainerMoveAsync(command, requestId);
        return requestId;
    }

    private async void SendContainerMoveAsync(ContainerMoveCommand command, uint requestId)
    {
        // Let the session record the request ID before a synchronous send failure
        // can report it back through ContainerMoveSendFailed.
        await Task.Yield();
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open)
        {
            ContainerMoveSendFailed?.Invoke(requestId);
            return;
        }
        try
        {
            await websocket.Send(NetworkProtocol.CreateContainerMove(requestId, command));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            ContainerMoveSendFailed?.Invoke(requestId);
        }
    }

    public async void SendOpenBlockContainer(BlockPosition position)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateOpenBlockContainerJson(position, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendUseDoor(BlockPosition position)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateUseDoorJson(position, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendCloseContainer(ContainerAddress address)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateCloseContainerJson(address, NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    public async void SendChunkRequest(int chunkX, int chunkZ, uint generation)
    {
        // Streaming is synchronization/control traffic, not a gameplay mutation. It
        // must remain available while the own-player snapshot is still arriving.
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        try
        {
            ChunkRequestSent?.Invoke(chunkX, chunkZ, generation);
            await websocket.Send(NetworkProtocol.CreateChunkRequest(NextSequence(), chunkX, chunkZ, generation));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public async void SendChunkRelease(int chunkX, int chunkZ, uint generation)
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        try
        {
            ChunkReleaseSent?.Invoke(chunkX, chunkZ, generation);
            await websocket.Send(NetworkProtocol.CreateChunkRelease(NextSequence(), chunkX, chunkZ, generation));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private async Task SendBreakingPacket(BinaryOpcode opcode, BlockPosition position, uint requestId = 0)
    {
        if (!IsSessionReady || !isJoined || websocket == null || websocket.State != WebSocketState.Open)
            return;

        try
        {
            await websocket.Send(NetworkProtocol.CreateBlockPositionPacket(
                opcode, requestId == 0 ? NextSequence() : requestId, position));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public void EndSession()
    {
        if (!lifecycleStarted && ConnectionState == NetworkConnectionState.Offline)
            return;
        lifecycleStarted = false;
        stopping = true;
        connectionAttemptInProgress = false;
        if (reconnectRoutine != null)
        {
            StopCoroutine(reconnectRoutine);
            reconnectRoutine = null;
        }
        CancelInvoke(nameof(SendPing));
        _ = CloseSocket();
    }

    private async Task CloseSocket()
    {
        SetConnectionState(NetworkConnectionState.Disconnecting);
        WebSocket closingSocket = websocket;
        websocket = null;
        isJoined = false;
        ResetSessionReadiness();
        if (closingSocket != null && closingSocket.State == WebSocketState.Open)
            await closingSocket.Close();
        if (websocket == null)
            SetConnectionState(NetworkConnectionState.Offline);
    }

    private void ScheduleReconnect()
    {
        if (stopping || terminalConnectionFailure || applicationInterrupted || !lifecycleStarted ||
            connectionAttemptInProgress || reconnectRoutine != null)
            return;
        SetConnectionStatus(ConnectionStatusKind.Failed, "Не удалось подключиться к серверу", true);
        reconnectRoutine = StartCoroutine(ReconnectAfterDelay());
    }

    private System.Collections.IEnumerator ReconnectAfterDelay()
    {
        SetConnectionState(NetworkConnectionState.Reconnecting);
        yield return new WaitForSecondsRealtime(AutomaticReconnectIntervalSeconds);
        reconnectRoutine = null;
        if (!stopping && lifecycleStarted && !connectionAttemptInProgress)
            _ = ConnectAsync(true);
    }

    private void SetConnectionState(NetworkConnectionState state)
    {
        if (ConnectionState == state)
            return;
        ConnectionState = state;
        diagnostics?.RecordConnectionState(state.ToString());
        ConnectionStateChanged?.Invoke(state);
    }

    private void SetConnectionStatus(ConnectionStatusKind kind, string message, bool canRetry)
    {
        var next = new ConnectionStatusInfo(kind, message, canRetry);
        if (ConnectionStatus.Kind == next.Kind && ConnectionStatus.Message == next.Message &&
            ConnectionStatus.CanRetry == next.CanRetry)
            return;
        ConnectionStatus = next;
        ConnectionStatusChanged?.Invoke(next);
    }

    private void SetTerminalConnectionFailure(ConnectionStatusKind kind, string message)
    {
        terminalConnectionFailure = true;
        connectionAttemptInProgress = false;
        if (reconnectRoutine != null)
        {
            StopCoroutine(reconnectRoutine);
            reconnectRoutine = null;
        }
        SetConnectionStatus(kind, message, true);
    }

    private void UpdateConnectionStatusForServerError(JsonWelcomePayload error)
    {
        string code = error?.code ?? string.Empty;
        string message = error?.messageI18n == null
            ? (string.IsNullOrWhiteSpace(error?.message) ? "Сервер отклонил действие" : error.message)
            : GameLocalization.Select(error.messageI18n.ru, error.messageI18n.en);
        if (code == "authentication_failed")
            SetTerminalConnectionFailure(ConnectionStatusKind.AuthenticationFailed, "Не удалось подтвердить вход. Попробуйте снова.");
        else if (!isJoined && (code == "unauthorized" || code == "banned"))
            SetTerminalConnectionFailure(ConnectionStatusKind.Banned, "Доступ к серверу ограничен");
        else if (!isJoined && (code == "unsupported" || code == "missing_capability"))
            SetTerminalConnectionFailure(ConnectionStatusKind.Incompatible, message);
        else if (!isJoined)
        {
            WebSocket failedSocket = websocket;
            websocket = null;
            connectionAttemptInProgress = false;
            ScheduleReconnect();
            _ = failedSocket?.Close();
        }
    }

    private void RejectRecipeCatalog(string reason)
    {
        Debug.LogError(reason);
        SetTerminalConnectionFailure(ConnectionStatusKind.Incompatible,
            "Список рецептов сервера некорректен");
        _ = websocket?.Close();
    }

    private static RecipeContentDefinition[] ConvertRecipeCatalog(JsonRecipeDefinition[] recipes)
    {
        return Array.ConvertAll(recipes, recipe => recipe == null ? null : new RecipeContentDefinition
        {
            key = recipe.key,
            group = recipe.group,
            type = recipe.type,
            station = recipe.station,
            ingredients = recipe.ingredients == null ? null : Array.ConvertAll(recipe.ingredients, ingredient =>
                ingredient == null ? null : new RecipeIngredientContentDefinition
                {
                    itemId = ingredient.itemId,
                    count = ingredient.count,
                }),
            result = recipe.result == null ? null : new RecipeIngredientContentDefinition
            {
                itemId = recipe.result.itemId,
                count = recipe.result.count,
            },
        });
    }

    public void RetryConnection()
    {
        if (stopping || !lifecycleStarted || connectionAttemptInProgress || !ConnectionStatus.CanRetry)
            return;
        terminalConnectionFailure = false;
        if (reconnectRoutine != null)
        {
            StopCoroutine(reconnectRoutine);
            reconnectRoutine = null;
        }
        WebSocket previous = websocket;
        websocket = null;
        isJoined = false;
        ResetSessionReadiness();
        if (previous != null && previous.State == WebSocketState.Open)
            _ = previous.Close();
        _ = ConnectAsync(false);
    }

    private void ResetSessionReadiness()
    {
        CancelInvoke(nameof(SendPing));
        pendingShopActions.Clear();
        activePlayerId = "";
        readiness.Reset();
        if (!sessionReady) return;
        sessionReady = false;
        SessionReadyChanged?.Invoke(false);
    }

    private void UpdateSessionReadiness()
    {
        if (sessionReady || !readiness.IsReady) return;
        sessionReady = true;
        connectionAttemptInProgress = false;
        SendGameplayReady();
        SetConnectionState(NetworkConnectionState.Ready);
        SetConnectionStatus(ConnectionStatusKind.Ready, "Готово", false);
        SessionReadyChanged?.Invoke(true);
        TrackProductEvent("session_ready");
    }

    private async void SendGameplayReady()
    {
        if (!isJoined || websocket == null || websocket.State != WebSocketState.Open) return;
        try { await websocket.SendText(NetworkProtocol.CreateGameplayReadyJson(NextSequence())); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    private void OnApplicationQuit()
    {
        EndSession();
    }

    private void OnDestroy()
    {
        EndSession();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        applicationHasFocus = hasFocus;
        HandleApplicationLifecycleChange();
    }

    private void OnApplicationPause(bool isPaused)
    {
        applicationIsPaused = isPaused;
        HandleApplicationLifecycleChange();
    }

    private void HandleApplicationLifecycleChange()
    {
        bool isInBackground = !applicationHasFocus || applicationIsPaused;
        if (isInBackground)
        {
            applicationBackgrounded = true;
            if (!adPlaybackActive && !ProductSettings.KeepOnlineConnectionInBackground)
                InterruptSessionForBrowserLifecycle();
            return;
        }

        if (!applicationBackgrounded)
            return;
        applicationBackgrounded = false;
        if (adPlaybackActive || ProductSettings.KeepOnlineConnectionInBackground)
            lastPongReceivedAt = Time.realtimeSinceStartupAsDouble;
        ResumeAfterBrowserLifecycle();
    }

    private void InterruptSessionForBrowserLifecycle()
    {
        if (applicationInterrupted)
            return;
        applicationInterrupted = true;
        transformSendTimer = 0f;
        if (isJoined) SessionInterrupted?.Invoke();
        ResetSessionReadiness();
        InterruptAndCloseStaleSocket();
    }

    private void ResumeAfterBrowserLifecycle()
    {
        applicationInterrupted = false;
        transformSendTimer = 0f;
        bool socketIsClosed = websocket == null || websocket.State == WebSocketState.Closed;
        if (ShouldScheduleReconnectAfterResume(lifecycleStarted, stopping, socketIsClosed))
            ScheduleReconnect();
    }

    public static bool ShouldScheduleReconnectAfterResume(bool lifecycleIsStarted, bool isStopping, bool socketIsClosed) =>
        lifecycleIsStarted && !isStopping && socketIsClosed;

    private void InterruptAndCloseStaleSocket()
    {
        WebSocket stale = websocket;
        if (stale == null) return;
        isJoined = false;
        ResetSessionReadiness();
        _ = stale.Close();
    }

    public static string ResolveServerUrl(string configuredUrl, string pageUrl)
    {
        // A selected server is authoritative. WebGL hosting and game-server hosting are independent:
        // production may expose many servers and must not silently replace the user's endpoint.
        if (!string.IsNullOrWhiteSpace(configuredUrl))
            return configuredUrl;

        if (!string.IsNullOrWhiteSpace(pageUrl) && Uri.TryCreate(pageUrl, UriKind.Absolute, out Uri page) &&
            (page.Scheme == Uri.UriSchemeHttp || page.Scheme == Uri.UriSchemeHttps))
        {
            var endpoint = new UriBuilder(page)
            {
                Scheme = page.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
                Path = "/ws",
                Query = string.Empty,
                Fragment = string.Empty
            };
            return endpoint.Uri.AbsoluteUri;
        }
        return "ws://localhost:3000";
    }
}
