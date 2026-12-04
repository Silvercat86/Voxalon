using System;

public sealed class ChunkVoxelStorage
{
    private readonly int width;
    private readonly int height;
    private ushort[,,] voxels;

    public int Width => width;
    public int Height => height;
    public ushort[,,] Voxels => voxels;

    public ChunkVoxelStorage(int width, int height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        this.width = width;
        this.height = height;
        voxels = new ushort[width, height, width];
    }

    public bool Contains(int x, int y, int z) =>
        x >= 0 && x < width && y >= 0 && y < height && z >= 0 && z < width;

    public ushort Get(int x, int y, int z)
    {
        if (!Contains(x, y, z)) throw new ArgumentOutOfRangeException();
        return voxels[x, y, z];
    }

    public void Set(int x, int y, int z, ushort voxel)
    {
        if (!Contains(x, y, z)) throw new ArgumentOutOfRangeException();
        voxels[x, y, z] = voxel;
    }

    public void Replace(ushort[,,] replacement)
    {
        if (replacement == null || replacement.GetLength(0) != width ||
            replacement.GetLength(1) != height || replacement.GetLength(2) != width)
            throw new ArgumentException("Voxel storage dimensions do not match", nameof(replacement));
        voxels = replacement;
    }

    public int ToFlatIndex(int x, int y, int z)
    {
        if (!Contains(x, y, z)) throw new ArgumentOutOfRangeException();
        return y * width * width + x * width + z;
    }

    public void FromFlatIndex(int index, out int x, out int y, out int z)
    {
        if (index < 0 || index >= width * height * width) throw new ArgumentOutOfRangeException(nameof(index));
        y = index / (width * width);
        int remainder = index % (width * width);
        x = remainder / width;
        z = remainder % width;
    }
}
