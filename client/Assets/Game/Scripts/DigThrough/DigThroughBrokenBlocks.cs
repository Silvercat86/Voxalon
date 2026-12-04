#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One bit per mineable wall cell; generated terrain is reconstructed from the seed.</summary>
public sealed class DigThroughBrokenBlocks
{
    public const string SaveKey = "BrokenMaskV1";
    private const int Width = DigThroughWalls.MaxX - DigThroughWalls.MinX + 1;
    private const int Height = DigThroughWalls.WallTopY - DigThroughWalls.FloorY;
    private static readonly int CellsPerWall = Width * Height *
        (DigThroughWalls.Levels[0].WallEndZ - DigThroughWalls.Levels[0].WallStartZ + 1);
    private static readonly int ByteCount = (CellsPerWall * DigThroughWalls.Levels.Length + 7) / 8;
    private readonly byte[] bits = new byte[ByteCount];

    public bool IsBroken(BlockPosition cell)
    {
        int index = IndexOf(cell);
        return index >= 0 && (bits[index >> 3] & (1 << (index & 7))) != 0;
    }

    public bool MarkBroken(BlockPosition cell)
    {
        int index = IndexOf(cell);
        if (index < 0) return false;
        byte bit = (byte)(1 << (index & 7));
        if ((bits[index >> 3] & bit) != 0) return false;
        bits[index >> 3] |= bit;
        return true;
    }

    public string Encode() => Convert.ToBase64String(bits);

    public static bool TryDecode(string encoded, out DigThroughBrokenBlocks result)
    {
        result = null;
        try
        {
            byte[] saved = Convert.FromBase64String(encoded);
            if (saved.Length != ByteCount) return false;
            result = new DigThroughBrokenBlocks();
            Array.Copy(saved, result.bits, ByteCount);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Commits the mask before deleting old chunk snapshots, so an interrupted migration is retryable.</summary>
    public static bool TryLoadOrMigrate(ILocalSessionStore store, out DigThroughBrokenBlocks result)
    {
        if (store.HasKey(SaveKey) && TryDecode(store.GetString(SaveKey), out result))
        {
            DeleteLegacyChunks(store);
            return true;
        }

        result = new DigThroughBrokenBlocks();
        var oldChunks = new Dictionary<long, ushort[]>();
        int chunkWidth = VoxelData.ChunkWidth;
        for (int x = (DigThroughWalls.MinX - 1) / chunkWidth;
             x <= (DigThroughWalls.MaxX + 1) / chunkWidth; x++)
        for (int z = DigThroughWalls.CorridorStartZ / chunkWidth;
             z <= DigThroughWalls.CorridorEndZ / chunkWidth; z++)
        {
            string key = ChunkKey(x, z);
            if (!store.HasKey(key)) continue;
            if (!Chunk.TryDecodeSavedVoxelMap(store.GetString(key), out ushort[] voxels))
            {
                Debug.LogWarning("Dig Through kept legacy chunks because migration could not read " + key);
                return false;
            }
            oldChunks.Add(((long)x << 32) | (uint)z, voxels);
        }

        for (int wall = 0; wall < DigThroughWalls.Levels.Length; wall++)
        for (int z = DigThroughWalls.Levels[wall].WallStartZ;
             z <= DigThroughWalls.Levels[wall].WallEndZ; z++)
        for (int y = DigThroughWalls.FloorY + 1; y <= DigThroughWalls.WallTopY; y++)
        for (int x = DigThroughWalls.MinX; x <= DigThroughWalls.MaxX; x++)
        {
            int chunkX = x / chunkWidth;
            int chunkZ = z / chunkWidth;
            if (!oldChunks.TryGetValue(((long)chunkX << 32) | (uint)chunkZ, out ushort[] voxels))
                continue;
            int localX = x - chunkX * chunkWidth;
            int localZ = z - chunkZ * chunkWidth;
            int index = (y * chunkWidth + localX) * chunkWidth + localZ;
            if (VoxelUtils.GetBlockID(voxels[index]) == (byte)Items.Empty)
                result.MarkBroken(new BlockPosition(x, y, z));
        }

        store.SetString(SaveKey, result.Encode());
        store.Save();
        DeleteLegacyChunks(store);
        return true;
    }

    private static void DeleteLegacyChunks(ILocalSessionStore store)
    {
        bool changed = false;
        int chunkWidth = VoxelData.ChunkWidth;
        for (int x = (DigThroughWalls.MinX - 1) / chunkWidth;
             x <= (DigThroughWalls.MaxX + 1) / chunkWidth; x++)
        for (int z = DigThroughWalls.CorridorStartZ / chunkWidth;
             z <= DigThroughWalls.CorridorEndZ / chunkWidth; z++)
        {
            string key = ChunkKey(x, z);
            if (!store.HasKey(key)) continue;
            store.DeleteKey(key);
            changed = true;
        }
        if (changed) store.Save();
    }

    private static string ChunkKey(int x, int z) => $"Chunk{x}_{z}";

    private static int IndexOf(BlockPosition cell)
    {
        int wall = DigThroughWalls.WallAt(cell);
        if (wall < 0) return -1;
        DigThroughWall level = DigThroughWalls.Levels[wall];
        return wall * CellsPerWall +
            ((cell.Z - level.WallStartZ) * Height + cell.Y - DigThroughWalls.FloorY - 1) * Width +
            cell.X - DigThroughWalls.MinX;
    }
}
#endif
