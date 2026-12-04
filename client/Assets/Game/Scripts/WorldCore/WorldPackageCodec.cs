using System;
using System.Collections.Generic;
using System.Security.Cryptography;

public static class WorldPackageCodec
{
    public static byte[] EncodeChunk(ushort[,,] voxels)
    {
        var result = new List<byte>(4096);
        ushort runValue = voxels[0, 0, 0];
        ushort runLength = 0;

        void Flush()
        {
            result.Add((byte)runLength);
            result.Add((byte)(runLength >> 8));
            result.Add((byte)runValue);
            result.Add((byte)(runValue >> 8));
        }

        for (int y = 0; y < VoxelData.ChunkHeight; y++)
        for (int x = 0; x < VoxelData.ChunkWidth; x++)
        for (int z = 0; z < VoxelData.ChunkWidth; z++)
        {
            ushort value = voxels[x, y, z];
            if (runLength > 0 && (value != runValue || runLength == ushort.MaxValue))
            {
                Flush();
                runLength = 0;
            }
            if (runLength == 0)
                runValue = value;
            runLength++;
        }
        if (runLength > 0)
            Flush();
        return result.ToArray();
    }

    public static ushort[,,] DecodeChunk(byte[] data)
    {
        if (data == null || data.Length == 0 || data.Length % 4 != 0)
            throw new ArgumentException("Invalid chunk RLE payload", nameof(data));

        var voxels = new ushort[VoxelData.ChunkWidth, VoxelData.ChunkHeight, VoxelData.ChunkWidth];
        int flatIndex = 0;
        int expected = VoxelData.ChunkWidth * VoxelData.ChunkHeight * VoxelData.ChunkWidth;
        for (int i = 0; i < data.Length; i += 4)
        {
            int count = data[i] | (data[i + 1] << 8);
            ushort value = (ushort)(data[i + 2] | (data[i + 3] << 8));
            if (count <= 0 || flatIndex + count > expected)
                throw new InvalidOperationException("Invalid chunk RLE run");
            for (int n = 0; n < count; n++, flatIndex++)
            {
                int y = flatIndex / (VoxelData.ChunkWidth * VoxelData.ChunkWidth);
                int remainder = flatIndex % (VoxelData.ChunkWidth * VoxelData.ChunkWidth);
                int x = remainder / VoxelData.ChunkWidth;
                int z = remainder % VoxelData.ChunkWidth;
                voxels[x, y, z] = value;
            }
        }
        if (flatIndex != expected)
            throw new InvalidOperationException("Incomplete chunk RLE payload");
        return voxels;
    }

    public static string Checksum(byte[] data)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(data);
        return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
    }
}
