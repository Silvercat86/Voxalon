using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class WorldPregenerator : MonoBehaviour
{
    [Header("World package")]
    [SerializeField] private string worldName = "Server World";
    [SerializeField] private int seed = 12345;
    [SerializeField, Min(1)] private int chunksX = 100;
    [SerializeField, Min(1)] private int chunksZ = 100;
    [SerializeField] private Vector3Int spawn = new Vector3Int(40, 70, 40);
    [SerializeField] private string exportFileName = "world-package.json";

    [Header("Frame budget")]
    [SerializeField, Min(1)] private int chunksPerFrame = 2;

    [Header("Optional UI")]
    [SerializeField] private Button pregenerateButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private Slider progressSlider;
    [SerializeField] private TMP_Text statusText;

    public bool IsRunning { get; private set; }
    public float Progress { get; private set; }
    public string LastExportPath { get; private set; }

    private bool cancelRequested;
    private Coroutine generationRoutine;
    private readonly ClientGameUiBindingScope uiBindings = new ClientGameUiBindingScope();

    private void Awake()
    {
        if (pregenerateButton != null)
            uiBindings.Bind(() => pregenerateButton.onClick.AddListener(StartPregeneration),
                () => pregenerateButton.onClick.RemoveListener(StartPregeneration));
        if (cancelButton != null)
            uiBindings.Bind(() => cancelButton.onClick.AddListener(CancelPregeneration),
                () => cancelButton.onClick.RemoveListener(CancelPregeneration));
        SetProgress(0f, "Ready to pregenerate");
    }

    private void OnDestroy()
    {
        uiBindings.Dispose();
    }

    [ContextMenu("Pregenerate and export world")]
    public void StartPregeneration()
    {
        if (IsRunning)
            return;
        if (!Application.isEditor && !Debug.isDebugBuild)
        {
            SetProgress(0f, "Pregeneration requires the Editor or a Development Build");
            return;
        }
        if (World.Instance != null && World.Instance.IsOnlineWorld)
        {
            SetProgress(0f, "Pregeneration is available only in offline mode");
            return;
        }
        if (World.Instance == null)
        {
            SetProgress(0f, "World instance is missing");
            return;
        }

        chunksX = Mathf.Clamp(chunksX, 1, VoxelData.WorldSizeInChunks);
        chunksZ = Mathf.Clamp(chunksZ, 1, VoxelData.WorldSizeInChunks);
        chunksPerFrame = Mathf.Max(1, chunksPerFrame);
        cancelRequested = false;
        LastExportPath = null;
        generationRoutine = StartCoroutine(PregenerateRoutine(World.Instance));
    }

    public void CancelPregeneration()
    {
        if (IsRunning)
            cancelRequested = true;
    }

    private IEnumerator PregenerateRoutine(World world)
    {
        IsRunning = true;
        if (pregenerateButton != null) pregenerateButton.interactable = false;
        if (cancelButton != null) cancelButton.interactable = true;
        var chunks = new List<WorldPackageChunk>(chunksX * chunksZ);
        var chunkIndexes = new Dictionary<long, int>(chunksX * chunksZ);
        var structureMods = new Dictionary<long, List<VoxelMod>>();

        world.BeginOfflinePregeneration(seed);
        int cleared = 0;
        int allChunkKeys = VoxelData.WorldSizeInChunks * VoxelData.WorldSizeInChunks;
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
        {
            ClientCloudPlayerPrefs.DeleteKey(LocalGameSaveKeys.For($"Chunk{x}_{z}"));
            if (++cleared % 128 == 0)
            {
                SetProgress(0f, $"Clearing saved chunks {cleared}/{allChunkKeys}");
                yield return null;
            }
        }
        ClientCloudPlayerPrefs.SetInt(LocalGameSaveKeys.For("OfflineWorldSeed"), seed);
        ClientCloudPlayerPrefs.Save();
        Debug.Log($"Cleared {cleared} offline chunk keys before pregeneration");

        int totalWork = chunksX * chunksZ;
        int completed = 0;

        for (int chunkX = 0; chunkX < chunksX && !cancelRequested; chunkX++)
        for (int chunkZ = 0; chunkZ < chunksZ && !cancelRequested; chunkZ++)
        {
            Chunk chunk = world.CreateDataOnlyChunk(chunkX, chunkZ);
            var generatedMods = new Queue<VoxelMod>();
            Vector3 origin = new Vector3(chunkX * VoxelData.ChunkWidth, 0, chunkZ * VoxelData.ChunkWidth);

            for (int y = 0; y < VoxelData.ChunkHeight; y++)
            {
                for (int x = 0; x < VoxelData.ChunkWidth; x++)
                for (int z = 0; z < VoxelData.ChunkWidth; z++)
                    chunk.VoxelMap[x, y, z] = world.GenerateVoxel(origin + new Vector3(x, y, z), chunk, generatedMods);
            }

            if (cancelRequested) break;
            world.GenerateUnderground(chunk);

            while (generatedMods.Count > 0)
            {
                VoxelMod mod = generatedMods.Dequeue();
                int targetX = Mathf.FloorToInt(mod.Position.x / VoxelData.ChunkWidth);
                int targetZ = Mathf.FloorToInt(mod.Position.z / VoxelData.ChunkWidth);
                if (targetX < 0 || targetZ < 0 || targetX >= chunksX || targetZ >= chunksZ ||
                    mod.Position.y < 0 || mod.Position.y >= VoxelData.ChunkHeight)
                    continue;
                long targetKey = ChunkKey(targetX, targetZ);
                if (!structureMods.TryGetValue(targetKey, out List<VoxelMod> list))
                {
                    list = new List<VoxelMod>();
                    structureMods.Add(targetKey, list);
                }
                list.Add(mod);
            }

            byte[] encoded = WorldPackageCodec.EncodeChunk(chunk.VoxelMap);
            int packageIndex = chunks.Count;
            chunkIndexes.Add(ChunkKey(chunkX, chunkZ), packageIndex);
            chunks.Add(new WorldPackageChunk
            {
                x = chunkX,
                z = chunkZ,
                checksum = WorldPackageCodec.Checksum(encoded),
                data = Convert.ToBase64String(encoded)
            });
            Chunk.SaveVoxelMapToPlayerPrefs(chunkX, chunkZ, chunk.VoxelMap);
            completed++;
            if (completed % 32 == 0)
                ClientCloudPlayerPrefs.Save();
            SetProgress((float)completed / totalWork, $"Generated {completed}/{totalWork} chunks");
            if (completed % chunksPerFrame == 0)
                yield return null;
        }

        if (!cancelRequested)
        {
            int applied = 0;
            foreach (var pair in structureMods)
            {
                WorldPackageChunk packageChunk = chunks[chunkIndexes[pair.Key]];
                ushort[,,] voxels = WorldPackageCodec.DecodeChunk(Convert.FromBase64String(packageChunk.data));
                foreach (VoxelMod mod in pair.Value)
                {
                    int localX = Mathf.FloorToInt(mod.Position.x) % VoxelData.ChunkWidth;
                    int localZ = Mathf.FloorToInt(mod.Position.z) % VoxelData.ChunkWidth;
                    if (localX < 0) localX += VoxelData.ChunkWidth;
                    if (localZ < 0) localZ += VoxelData.ChunkWidth;
                    voxels[localX, Mathf.FloorToInt(mod.Position.y), localZ] =
                        VoxelUtils.ComposeVoxel((byte)mod.BlockId, 0);
                }
                byte[] encoded = WorldPackageCodec.EncodeChunk(voxels);
                packageChunk.data = Convert.ToBase64String(encoded);
                packageChunk.checksum = WorldPackageCodec.Checksum(encoded);
                Chunk.SaveVoxelMapToPlayerPrefs(packageChunk.x, packageChunk.z, voxels);
                applied++;
                if (applied % 8 == 0)
                {
                    ClientCloudPlayerPrefs.Save();
                    SetProgress(1f, $"Applying structures {applied}/{structureMods.Count}");
                    yield return null;
                }
            }

            var package = new WorldPackage
            {
                worldId = Guid.NewGuid().ToString("D"),
                worldName = worldName,
                seed = seed,
                size = new WorldPackageSize
                {
                    chunksX = chunksX,
                    chunksZ = chunksZ,
                    chunkWidth = VoxelData.ChunkWidth,
                    chunkHeight = VoxelData.ChunkHeight
                },
                spawn = new[] { spawn.x, spawn.y, spawn.z },
                chunks = chunks.ToArray()
            };

            SetProgress(1f, "Serializing world package");
            yield return null;
            string json = JsonUtility.ToJson(package, false);
            string safeName = string.IsNullOrWhiteSpace(exportFileName) ? "world-package.json" : Path.GetFileName(exportFileName);
            if (!safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                safeName += ".json";
            LastExportPath = Path.Combine(Application.persistentDataPath, safeName);
            File.WriteAllText(LastExportPath, json);
            SetProgress(1f, $"Exported: {LastExportPath}");
            Debug.Log($"World package exported to {LastExportPath}");
        }
        else
        {
            SetProgress(Progress, "Pregeneration cancelled");
        }

        ClientCloudPlayerPrefs.Save();
        Debug.Log($"Saved {completed} pregenerated chunks to PlayerPrefs; updated {(cancelRequested ? 0 : structureMods.Count)} chunks with structures");
        yield return world.FinishOfflinePregeneration();
        chunks.Clear();
        structureMods.Clear();
        IsRunning = false;
        generationRoutine = null;
        if (pregenerateButton != null) pregenerateButton.interactable = true;
        if (cancelButton != null) cancelButton.interactable = false;
    }

    private void SetProgress(float value, string message)
    {
        Progress = Mathf.Clamp01(value);
        if (progressSlider != null)
            progressSlider.value = Progress;
        if (statusText != null)
            statusText.text = message;
    }

    private static long ChunkKey(int x, int z)
    {
        return ((long)x << 32) | (uint)z;
    }
}
