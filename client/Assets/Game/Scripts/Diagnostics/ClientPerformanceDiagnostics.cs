using Unity.Profiling;
using UnityEngine;

public sealed class ClientPerformanceDiagnostics : MonoBehaviour
{
    public static readonly ProfilerMarker NetworkMessage = new ProfilerMarker("Minecraft.Network.ReceiveMessage");
    public static readonly ProfilerMarker PlayerStateDispatch = new ProfilerMarker("Minecraft.Network.DispatchPlayerStates");
    public static readonly ProfilerMarker BlockChangeDispatch = new ProfilerMarker("Minecraft.Network.DispatchBlockChanges");
    public static readonly ProfilerMarker RemotePlayerLifetime = new ProfilerMarker("Minecraft.RemotePlayers.LifetimeScan");
    public static readonly ProfilerMarker RemotePlayerSpawn = new ProfilerMarker("Minecraft.RemotePlayers.Spawn");
    public static readonly ProfilerMarker RemotePlayerPushState = new ProfilerMarker("Minecraft.RemotePlayers.PushState");
    public static readonly ProfilerMarker RemotePlayerUpdate = new ProfilerMarker("Minecraft.RemotePlayers.UpdateView");
    public static readonly ProfilerMarker RemotePlayerAnimation = new ProfilerMarker("Minecraft.RemotePlayers.Animate");
    public static readonly ProfilerMarker ChunkMeshBuild = new ProfilerMarker("Minecraft.World.ChunkMeshBuild");
    public static readonly ProfilerMarker ChunkMeshApply = new ProfilerMarker("Minecraft.World.ChunkMeshApply");

    private static int statesThisInterval;
    private static int statePacketsThisInterval;
    private static int viewUpdatesThisInterval;
    private static int activeRemotePlayers;
    private static int chunkLoadQueue;
    private static int chunkMeshQueue;
    private static int chunkUnloadQueue;
    private static long chunkSnapshotBytesThisInterval;
    private static double chunkMeshMillisecondsThisInterval;
    private static int chunkMeshBuildsThisInterval;

#if DEVELOPMENT_BUILD || UNITY_EDITOR
    private float clientStartedAt;
    private float bootstrapReadyAt = -1f;
    private float joinedAt = -1f;
    private float firstControllableAt = -1f;
    private int reconnectCount;
    private float intervalStartedAt;
    private int framesThisInterval;
    private float fps;
    private float frameMilliseconds;
    private float worstFrameMilliseconds;
    private float intervalWorstFrameMilliseconds;
    private int statesPerSecond;
    private int statePacketsPerSecond;
    private int viewUpdatesPerSecond;
    private float chunkSnapshotKilobytesPerSecond;
    private float averageChunkMeshMilliseconds;
    private float allocatedMemoryMegabytes;
    private bool showOverlay;
    private GUIStyle labelStyle;
#endif

    public static void RecordPlayerStates(int count)
    {
        statesThisInterval += count;
        statePacketsThisInterval++;
    }

    public static void RecordRemoteViewUpdate()
    {
        viewUpdatesThisInterval++;
    }

    public static void SetActiveRemotePlayers(int count)
    {
        activeRemotePlayers = count;
    }

    public static void SetChunkQueues(int load, int mesh, int unload)
    {
        chunkLoadQueue = load;
        chunkMeshQueue = mesh;
        chunkUnloadQueue = unload;
    }

    public static void RecordChunkSnapshotBytes(int bytes) => chunkSnapshotBytesThisInterval += Mathf.Max(0, bytes);

    public static void RecordChunkMeshBuild(double milliseconds)
    {
        chunkMeshMillisecondsThisInterval += milliseconds;
        chunkMeshBuildsThisInterval++;
    }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
    private void Awake()
    {
        intervalStartedAt = Time.realtimeSinceStartup;
        clientStartedAt = intervalStartedAt;
    }

    public void MarkGameplayBootstrapReady()
    {
        if (bootstrapReadyAt < 0f)
            bootstrapReadyAt = Time.realtimeSinceStartup;
    }

    public void RecordConnectionState(string state)
    {
        if (state == "Reconnecting") reconnectCount++;
        if (state == "Synchronizing" && joinedAt < 0f)
            joinedAt = Time.realtimeSinceStartup;
        if (state != "Ready") return;
        float now = Time.realtimeSinceStartup;
        if (bootstrapReadyAt >= 0f && firstControllableAt < 0f) firstControllableAt = now;
    }

    private void Update()
    {
        framesThisInterval++;
        intervalWorstFrameMilliseconds = Mathf.Max(
            intervalWorstFrameMilliseconds,
            Time.unscaledDeltaTime * 1000f);

        if (Input.GetKeyDown(KeyCode.F8))
            showOverlay = !showOverlay;

        float now = Time.realtimeSinceStartup;
        float elapsed = now - intervalStartedAt;
        if (elapsed < 1f)
            return;

        fps = framesThisInterval / elapsed;
        frameMilliseconds = fps > 0f ? 1000f / fps : 0f;
        worstFrameMilliseconds = intervalWorstFrameMilliseconds;
        statesPerSecond = Mathf.RoundToInt(statesThisInterval / elapsed);
        statePacketsPerSecond = Mathf.RoundToInt(statePacketsThisInterval / elapsed);
        viewUpdatesPerSecond = Mathf.RoundToInt(viewUpdatesThisInterval / elapsed);
        chunkSnapshotKilobytesPerSecond = (float)(chunkSnapshotBytesThisInterval / 1024d / elapsed);
        averageChunkMeshMilliseconds = chunkMeshBuildsThisInterval > 0
            ? (float)(chunkMeshMillisecondsThisInterval / chunkMeshBuildsThisInterval)
            : 0f;
        allocatedMemoryMegabytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);

        framesThisInterval = 0;
        intervalWorstFrameMilliseconds = 0f;
        statesThisInterval = 0;
        statePacketsThisInterval = 0;
        viewUpdatesThisInterval = 0;
        chunkSnapshotBytesThisInterval = 0;
        chunkMeshMillisecondsThisInterval = 0;
        chunkMeshBuildsThisInterval = 0;
        intervalStartedAt = now;
    }

    private void OnGUI()
    {
        if (!showOverlay)
            return;

        labelStyle ??= new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize = 15,
            normal = { textColor = Color.white }
        };

        string text =
            $"Client performance (F8)\n" +
            $"Join: {ElapsedOrPending(joinedAt):0.00}s  First control: {ElapsedOrPending(firstControllableAt):0.00}s  Reconnects: {reconnectCount}\n" +
            $"FPS: {fps:0.0}  Frame: {frameMilliseconds:0.00} ms  Worst: {worstFrameMilliseconds:0.00} ms\n" +
            $"Remote players: {activeRemotePlayers}\n" +
            $"Chunk queues: load {chunkLoadQueue}, mesh {chunkMeshQueue}, unload {chunkUnloadQueue}\n" +
            $"Chunk mesh: {averageChunkMeshMilliseconds:0.00} ms  snapshots: {chunkSnapshotKilobytesPerSecond:0.0} KiB/s\n" +
            $"Allocated memory: {allocatedMemoryMegabytes:0.0} MiB\n" +
            $"Player states: {statesPerSecond}/s  packets: {statePacketsPerSecond}/s\n" +
            $"Remote view updates: {viewUpdatesPerSecond}/s";
        GUI.Box(new Rect(10f, 10f, 500f, 192f), text, labelStyle);
    }

    private float ElapsedOrPending(float timestamp) => timestamp < 0f ? -1f : timestamp - clientStartedAt;
#endif

#if !DEVELOPMENT_BUILD && !UNITY_EDITOR
    public void MarkGameplayBootstrapReady() { }
    public void RecordConnectionState(string state) { }
#endif
}
