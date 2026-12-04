using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LZStringCSharp;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Exports saved offline chunks for the server's admin world layer.</summary>
[DisallowMultipleComponent]
public sealed class AdminChunkExporter : MonoBehaviour
{
    [Serializable]
    private sealed class AdminChunkPackage
    {
        public int schemaVersion = 1;
        public string baseWorldId;
        public int seed;
        public int generatorVersion;
        public int blockRegistryVersion;
        public WorldPackageSize size;
        public WorldPackageChunk[] chunks;
    }

    [Header("Base world package")]
    [SerializeField] private string baseWorldPackagePath = "world-package.json";
    [SerializeField] private string exportFileName = "admin-chunks.json";

    [Header("Chunk selection (inclusive)")]
    [SerializeField] private int minChunkX;
    [SerializeField] private int maxChunkX = 99;
    [SerializeField] private int minChunkZ;
    [SerializeField] private int maxChunkZ = 99;

    [Header("Optional UI")]
    [SerializeField] private Button exportButton;
    [SerializeField] private TMP_Text statusText;

    public bool IsRunning { get; private set; }
    public float Progress { get; private set; }
    public string LastExportPath { get; private set; }

    private void Awake() => exportButton?.onClick.AddListener(ExportSavedChunks);
    private void OnDestroy() => exportButton?.onClick.RemoveListener(ExportSavedChunks);

    [ContextMenu("Export saved admin chunks")]
    public void ExportSavedChunks()
    {
        if (IsRunning) return;
        if (World.Instance == null || World.Instance.IsOnlineWorld)
        {
            ReportError("Admin chunks can be exported only from an offline world in Play Mode.");
            return;
        }
        ExportNow(World.Instance);
    }

    private void ExportNow(World world)
    {
        IsRunning = true;
        Progress = 0f;
        if (exportButton != null) exportButton.interactable = false;
        try
        {
            string sourcePath = Path.IsPathRooted(baseWorldPackagePath)
                ? baseWorldPackagePath : Path.Combine(Application.persistentDataPath, baseWorldPackagePath);
            WorldPackage baseWorld = ReadPackageHeader(sourcePath);
            if (baseWorld.schemaVersion != 1 || string.IsNullOrEmpty(baseWorld.worldId) ||
                baseWorld.size == null || baseWorld.size.chunksX <= 0 || baseWorld.size.chunksZ <= 0 ||
                baseWorld.size.chunkWidth != VoxelData.ChunkWidth ||
                baseWorld.size.chunkHeight != VoxelData.ChunkHeight || baseWorld.seed != world.Seed)
                throw new InvalidDataException("Base world metadata does not match the active offline world seed or chunk format.");

            int firstX = Mathf.Clamp(minChunkX, 0, baseWorld.size.chunksX - 1);
            int lastX = Mathf.Clamp(maxChunkX, 0, baseWorld.size.chunksX - 1);
            int firstZ = Mathf.Clamp(minChunkZ, 0, baseWorld.size.chunksZ - 1);
            int lastZ = Mathf.Clamp(maxChunkZ, 0, baseWorld.size.chunksZ - 1);
            if (firstX > lastX || firstZ > lastZ)
                throw new InvalidDataException("Invalid chunk selection: minimum exceeds maximum.");

            world.FlushOfflineChunkChanges();
            var chunks = new List<WorldPackageChunk>();
            int total = (lastX - firstX + 1) * (lastZ - firstZ + 1);
            int visited = 0;
            Debug.Log($"[AdminChunkExporter] Scanning saved chunks X {firstX}..{lastX}, Z {firstZ}..{lastZ}; base world {baseWorld.worldId}, seed {baseWorld.seed}.");
            for (int x = firstX; x <= lastX; x++)
            for (int z = firstZ; z <= lastZ; z++)
            {
                string key = $"Chunk{x}_{z}";
                if (ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key)))
                {
                    ushort[,,] voxels = DecodeSavedChunk(ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(key)), key);
                    byte[] encoded = WorldPackageCodec.EncodeChunk(voxels);
                    chunks.Add(new WorldPackageChunk
                    {
                        x = x, z = z, data = Convert.ToBase64String(encoded),
                        checksum = WorldPackageCodec.Checksum(encoded)
                    });
                    Debug.Log($"[AdminChunkExporter] Exported chunk {x},{z} ({encoded.Length} encoded bytes).");
                }
                Progress = ++visited / (float)total;
                if (visited % 16 == 0)
                    SetStatus($"Scanned {visited}/{total}; saved chunks: {chunks.Count}");
            }
            if (chunks.Count == 0)
                throw new InvalidOperationException("No saved chunks exist in the selected range.");

            var package = new AdminChunkPackage
            {
                baseWorldId = baseWorld.worldId, seed = baseWorld.seed,
                generatorVersion = baseWorld.generatorVersion,
                blockRegistryVersion = baseWorld.blockRegistryVersion,
                size = baseWorld.size, chunks = chunks.ToArray()
            };
            string safeName = Path.GetFileName(string.IsNullOrWhiteSpace(exportFileName) ? "admin-chunks.json" : exportFileName);
            if (!safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) safeName += ".json";
            LastExportPath = Path.Combine(Application.persistentDataPath, safeName);
            File.WriteAllText(LastExportPath, JsonUtility.ToJson(package));
            Debug.Log($"[AdminChunkExporter] Export complete: {chunks.Count} chunks -> {LastExportPath}");
            SetStatus($"Exported {chunks.Count} chunks: {LastExportPath}");
        }
        catch (Exception error)
        {
            ReportError(error.Message);
        }
        finally
        {
            if (exportButton != null) exportButton.interactable = true;
            IsRunning = false;
        }
    }

    private static WorldPackage ReadPackageHeader(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Base world package was not found", path);
        var prefix = new StringBuilder();
        var buffer = new char[4096];
        using (var reader = new StreamReader(path))
        {
            while (prefix.Length < 65536)
            {
                int count = reader.Read(buffer, 0, buffer.Length);
                if (count == 0) break;
                prefix.Append(buffer, 0, count);
                int chunksAt = prefix.ToString().IndexOf("\"chunks\"", StringComparison.Ordinal);
                if (chunksAt >= 0)
                    return JsonUtility.FromJson<WorldPackage>(prefix.ToString(0, chunksAt) + "\"chunks\":[]}");
            }
        }
        throw new InvalidDataException("Could not read metadata from the base world package.");
    }

    private static ushort[,,] DecodeSavedChunk(string saved, string key)
    {
        if (string.IsNullOrEmpty(saved) || !saved.StartsWith("AAv3:", StringComparison.Ordinal))
            throw new InvalidDataException($"Saved chunk {key} is not in AAv3 format.");
        string base64 = LZString.DecompressFromBase64(saved.Substring(5));
        if (string.IsNullOrEmpty(base64)) throw new InvalidDataException($"Cannot decompress saved chunk {key}.");
        byte[] bytes = Convert.FromBase64String(base64);
        if (bytes.Length < 5 || bytes[0] != 0 || (bytes.Length - 1) % 4 != 0)
            throw new InvalidDataException($"Invalid saved chunk payload {key}.");
        byte[] rle = new byte[bytes.Length - 1];
        Buffer.BlockCopy(bytes, 1, rle, 0, rle.Length);
        return WorldPackageCodec.DecodeChunk(rle);
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    private void ReportError(string message)
    {
        Debug.LogError("[AdminChunkExporter] " + message);
        SetStatus("Export failed: " + message);
    }
}
