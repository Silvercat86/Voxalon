using System;

[Serializable]
public readonly struct BlockPosition : IEquatable<BlockPosition>
{
    public readonly int X;
    public readonly int Y;
    public readonly int Z;

    public BlockPosition(int x, int y, int z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public bool Equals(BlockPosition other) => X == other.X && Y == other.Y && Z == other.Z;
    public override bool Equals(object obj) => obj is BlockPosition other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => $"({X}, {Y}, {Z})";
}
