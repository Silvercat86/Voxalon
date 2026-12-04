using System;
using System.Collections;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.Networking;
using UnityEngine.Rendering;
#endif

/// <summary>Editor-only building mode for the offline world.</summary>
public sealed class DebugMenu : MonoBehaviour
{
    public static DebugMenu Instance { get; private set; }

    private bool creativeModeActive;
    private bool creativeFlightActive;
    private bool areaBreakActive;

#if UNITY_EDITOR
    // Mirrors the local Docker compose defaults and the backend's default PvP radius.
    private const float OfflineSafeRadius = 50f;
    private const float OfflineBlockProtectionRadius = 75f;
    private const float ZoneGridStep = 8f;

    [Serializable]
    private sealed class ServerZones
    {
        public int version = 0;
        public string shape = string.Empty;
        public float centerX = 0f;
        public float centerZ = 0f;
        public float playerSpawnX = 0f;
        public float playerSpawnY = 0f;
        public float playerSpawnZ = 0f;
        public float safeRadius = 0f;
        public float blockProtectionRadius = 0f;
    }

    [SerializeField] private string zonePolicyUrl = "http://127.0.0.1:3000/world-zones";
    private bool zonesVisible;
    private bool zonesLoading;
    private ServerZones zones;
    private string zoneStatus = "No server zone data";
    private Material zoneLineMaterial;
#endif

    public bool IsCreativeModeActive =>
#if UNITY_EDITOR
        creativeModeActive && World.Instance != null && !World.Instance.IsOnlineWorld;
#else
        false;
#endif

    public bool IsGodMineEnabled() => IsCreativeModeActive;
    public bool IsGodModeEnabled() => IsCreativeModeActive;
    public bool IsDebugMode() => IsCreativeModeActive;
    public bool IsCreativeInventoryEnabled() => IsCreativeModeActive;
    public bool IsCreativeFlightActive => IsCreativeModeActive && creativeFlightActive;
    public bool IsCreativeAreaBreakActive => IsCreativeModeActive && areaBreakActive;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

#if UNITY_EDITOR
    private void Update()
    {
        if (World.Instance == null)
        {
            creativeModeActive = false;
            creativeFlightActive = false;
            areaBreakActive = false;
            zonesVisible = false;
            return;
        }
        if (World.Instance.IsOnlineWorld)
        {
            creativeModeActive = false;
            creativeFlightActive = false;
            areaBreakActive = false;
        }
        if (Player.Instance == null || Player.Instance.InputReader?.GameplayEnabled != true)
            return;

        if (!World.Instance.IsOnlineWorld && Input.GetKeyDown(KeyCode.G))
        {
            creativeModeActive = !creativeModeActive;
            creativeFlightActive = creativeModeActive;
            areaBreakActive = false;
            zonesVisible = creativeModeActive;
            if (zonesVisible) RefreshZones();
            Debug.Log(creativeModeActive
                ? "Offline creative mode enabled (G). Shift + mouse wheel selects blocks."
                : "Offline creative mode disabled (G).");
        }
        if (IsCreativeModeActive && Input.GetKeyDown(KeyCode.L))
        {
            creativeFlightActive = !creativeFlightActive;
            Debug.Log($"Creative movement: {(creativeFlightActive ? "flight" : "walking")} (L).");
        }
        if (IsCreativeModeActive && Input.GetKeyDown(KeyCode.Y))
        {
            areaBreakActive = !areaBreakActive;
            Debug.Log($"Creative 5x5x5 block destruction {(areaBreakActive ? "enabled" : "disabled")} (Y).");
        }
        if (Input.GetKeyDown(KeyCode.B))
        {
            zonesVisible = !zonesVisible;
            if (zonesVisible) RefreshZones();
        }
        if (zonesVisible && Input.GetKeyDown(KeyCode.F5)) RefreshZones();
    }

    private void OnGUI()
    {
        if (!IsCreativeModeActive && !zonesVisible) return;

        bool creative = IsCreativeModeActive;
        string label = creative
            ? $"Creative [G]  |  Movement [L]: {(creativeFlightActive ? "flight" : "walking")}\n" +
              $"5x5x5 destruction [Y]: {(areaBreakActive ? "ON" : "OFF")}\n" +
              "Shift+Wheel: blocks  |  Space/C: fly up/down\n"
            : string.Empty;
        if (zonesVisible && zones != null)
        {
            Vector3 position = Player.Instance != null ? Player.Instance.Position : Vector3.zero;
            label += World.Instance != null && !World.Instance.IsOnlineWorld
                ? $"Local server zones [B]  |  center {zones.centerX:0},{zones.centerZ:0}\n"
                : $"Zones [B/F5]  |  center {zones.centerX:0},{zones.centerZ:0}  |  spawn {zones.playerSpawnX:0},{zones.playerSpawnZ:0}\n";
            label += $"Cyan: PvP safe square R={zones.safeRadius:0}, boundary {DistanceToSquareBoundary(position, zones, zones.safeRadius):0} blocks\n";
            label += zones.blockProtectionRadius > 0f
                ? $"Orange: building forbidden square R={zones.blockProtectionRadius:0}, boundary {DistanceToSquareBoundary(position, zones, zones.blockProtectionRadius):0} blocks"
                : World.Instance != null && !World.Instance.IsOnlineWorld
                    ? "Orange: building protection is disabled on the local server"
                    : "Orange: building protection is disabled on this server";
        }
        else if (zonesVisible)
            label += $"Server zones [B], refresh [F5]: {zoneStatus}";

        float boxHeight = (zonesVisible ? 92f : 40f) + (creative ? 36f : 0f);
        GUI.Box(new Rect(12f, Screen.height - boxHeight - 12f, 440f, boxHeight), label);
    }

    private void RefreshZones()
    {
        if (World.Instance != null && !World.Instance.IsOnlineWorld)
        {
            float center = VoxelData.WorldSizeInChunks * VoxelData.ChunkWidth / 2f;
            zones = new ServerZones
            {
                version = 3,
                shape = "square",
                centerX = center,
                centerZ = center,
                safeRadius = OfflineSafeRadius,
                blockProtectionRadius = OfflineBlockProtectionRadius,
            };
            zoneStatus = "local server settings";
            return;
        }
        if (!zonesLoading) StartCoroutine(LoadZones());
    }

    private IEnumerator LoadZones()
    {
        zonesLoading = true;
        zones = null;
        zoneStatus = "loading from server...";
        using (var request = UnityWebRequest.Get(zonePolicyUrl))
        {
            request.timeout = 5;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
                zoneStatus = $"unavailable ({request.error})";
            else
            {
                ServerZones loaded = JsonUtility.FromJson<ServerZones>(request.downloadHandler.text);
                if (loaded != null && loaded.version == 3 && loaded.shape == "square" &&
                    IsFinite(loaded.centerX) && IsFinite(loaded.centerZ) &&
                    IsFinite(loaded.playerSpawnX) && IsFinite(loaded.playerSpawnY) && IsFinite(loaded.playerSpawnZ) &&
                    IsFinite(loaded.safeRadius) && IsFinite(loaded.blockProtectionRadius) &&
                    loaded.safeRadius >= 0f && loaded.blockProtectionRadius >= 0f)
                {
                    if (World.Instance != null && World.Instance.IsOnlineWorld)
                    {
                        zones = loaded;
                        zoneStatus = "loaded";
                    }
                }
                else zoneStatus = "invalid server zone data";
            }
        }
        zonesLoading = false;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static float DistanceToSquareBoundary(Vector3 position, ServerZones zone, float radius)
    {
        float dx = Mathf.Abs(position.x - zone.centerX);
        float dz = Mathf.Abs(position.z - zone.centerZ);
        float outsideX = Mathf.Max(0f, dx - radius);
        float outsideZ = Mathf.Max(0f, dz - radius);
        return outsideX > 0f || outsideZ > 0f
            ? Mathf.Sqrt(outsideX * outsideX + outsideZ * outsideZ)
            : radius - Mathf.Max(dx, dz);
    }

    private void OnRenderObject()
    {
        if (!zonesVisible || zones == null) return;
        if (zoneLineMaterial == null)
        {
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return;
            zoneLineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            zoneLineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            zoneLineMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            zoneLineMaterial.SetInt("_Cull", (int)CullMode.Off);
            zoneLineMaterial.SetInt("_ZWrite", 0);
            zoneLineMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
        }

        zoneLineMaterial.SetPass(0);
        GL.PushMatrix();
        GL.MultMatrix(Matrix4x4.identity);
        GL.Begin(GL.LINES);
        DrawZone(zones.centerX, zones.centerZ, zones.safeRadius, new Color(0.1f, 1f, 1f, 0.8f));
        DrawZone(zones.centerX, zones.centerZ, zones.blockProtectionRadius,
            new Color(1f, 0.5f, 0.1f, 0.85f));
        GL.End();
        GL.PopMatrix();
    }

    private static void DrawZone(float centerX, float centerZ, float radius, Color color)
    {
        if (radius <= 0f) return;
        float minX = centerX - radius, maxX = centerX + radius;
        float minZ = centerZ - radius, maxZ = centerZ + radius;
        const float bottom = 1f;
        float top = VoxelData.ChunkHeight - 1f;

        GL.Color(new Color(color.r, color.g, color.b, color.a * 0.35f));
        for (float y = ZoneGridStep; y < top; y += ZoneGridStep)
            DrawZoneOutline(minX, maxX, minZ, maxZ, y);
        for (float offset = ZoneGridStep; offset < radius * 2f; offset += ZoneGridStep)
        {
            DrawZoneVertical(minX + offset, minZ, bottom, top);
            DrawZoneVertical(minX + offset, maxZ, bottom, top);
            DrawZoneVertical(minX, minZ + offset, bottom, top);
            DrawZoneVertical(maxX, minZ + offset, bottom, top);
        }

        GL.Color(color);
        DrawZoneOutline(minX, maxX, minZ, maxZ, bottom);
        DrawZoneOutline(minX, maxX, minZ, maxZ, top);
        DrawZoneVertical(minX, minZ, bottom, top);
        DrawZoneVertical(maxX, minZ, bottom, top);
        DrawZoneVertical(maxX, maxZ, bottom, top);
        DrawZoneVertical(minX, maxZ, bottom, top);
    }

    private static void DrawZoneOutline(float minX, float maxX, float minZ, float maxZ, float y)
    {
        GL.Vertex3(minX, y, minZ); GL.Vertex3(maxX, y, minZ);
        GL.Vertex3(maxX, y, minZ); GL.Vertex3(maxX, y, maxZ);
        GL.Vertex3(maxX, y, maxZ); GL.Vertex3(minX, y, maxZ);
        GL.Vertex3(minX, y, maxZ); GL.Vertex3(minX, y, minZ);
    }

    private static void DrawZoneVertical(float x, float z, float bottom, float top)
    {
        GL.Vertex3(x, bottom, z);
        GL.Vertex3(x, top, z);
    }
#endif

    private void OnDisable()
    {
        creativeModeActive = false;
        creativeFlightActive = false;
        areaBreakActive = false;
#if UNITY_EDITOR
        zonesVisible = false;
#endif
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
#if UNITY_EDITOR
        if (zoneLineMaterial != null) Destroy(zoneLineMaterial);
#endif
    }
}
