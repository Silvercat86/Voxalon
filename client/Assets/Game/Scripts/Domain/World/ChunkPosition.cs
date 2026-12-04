using System;

public readonly struct ChunkPosition : IEquatable<ChunkPosition>
{
    public readonly int X;
    public readonly int Z;

    public ChunkPosition(int x, int z)
    {
        X = x;
        Z = z;
    }

    public static ChunkPosition FromBlock(BlockPosition block, int chunkWidth)
    {
        if (chunkWidth <= 0) throw new ArgumentOutOfRangeException(nameof(chunkWidth));
        return new ChunkPosition(FloorDivide(block.X, chunkWidth), FloorDivide(block.Z, chunkWidth));
    }

    private static int FloorDivide(int value, int divisor)
    {
        int quotient = value / divisor;
        int remainder = value % divisor;
        return remainder < 0 ? quotient - 1 : quotient;
    }

    public bool Equals(ChunkPosition other) => X == other.X && Z == other.Z;
    public override bool Equals(object obj) => obj is ChunkPosition other && Equals(other);
    public override int GetHashCode() => unchecked((X * 397) ^ Z);
    public override string ToString() => $"({X}, {Z})";
}
