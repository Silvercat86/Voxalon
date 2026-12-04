#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using UnityEngine;

public readonly struct DigThroughWall
{
    public readonly string Name;
    public readonly string Tool;
    public readonly int SpawnZ;
    public readonly Items Primary;
    public readonly Items Hard;
    public readonly Items Ore;
    public readonly Items Rare;

    public DigThroughWall(string name, string tool, int spawnZ, Items primary, Items hard, Items ore, Items rare)
    {
        Name = name; Tool = tool; SpawnZ = spawnZ;
        Primary = primary; Hard = hard; Ore = ore; Rare = rare;
    }

    public int WallStartZ => SpawnZ + 4;
    public int WallEndZ => SpawnZ + 20;
    public int ExitZ => SpawnZ + 23;
    public Vector3 Spawn => new Vector3(800.5f, 99f, SpawnZ + .5f);
}

public static class DigThroughWalls
{
    public const int MinX = 794;
    public const int MaxX = 806;
    public const int FloorY = 98;
    public const int WallTopY = 104;
    public static readonly DigThroughWall[] Levels =
    {
        new DigThroughWall("Stone Wall", "Basic Pickaxe", 800, Items.Stone, Items.StoneBricks, Items.CoalOre, Items.IronOre),
        new DigThroughWall("Reinforced Wall", "Heavy Pickaxe", 840, Items.StoneBricks, Items.Obsidian, Items.IronOre, Items.GoldOre),
        new DigThroughWall("Crystal Wall", "Resonance Pickaxe", 880, Items.Glass, Items.DiamondBlock, Items.GoldOre, Items.DiamondOre)
    };
    public static int CorridorStartZ => Levels[0].SpawnZ - 4;
    public static int CorridorEndZ => Levels[Levels.Length - 1].ExitZ + 4;

    public static int WallAt(BlockPosition cell)
    {
        if (cell.X < MinX || cell.X > MaxX || cell.Y <= FloorY || cell.Y > WallTopY) return -1;
        for (int i = 0; i < Levels.Length; i++)
            if (cell.Z >= Levels[i].WallStartZ && cell.Z <= Levels[i].WallEndZ) return i;
        return -1;
    }

    public static bool ContainsPlayer(int level, Vector3 position)
    {
        if (level < 0 || level >= Levels.Length) return false;
        int startZ = level == 0 ? CorridorStartZ + 1 : Levels[level - 1].WallEndZ + 1;
        int endZ = level + 1 < Levels.Length ? Levels[level].WallEndZ + 1 : CorridorEndZ;
        return ContainsCorridorPlayer(position) && position.z >= startZ && position.z < endZ;
    }

    public static bool ContainsCorridorPlayer(Vector3 position) =>
        position.x > MinX - .5f && position.x < MaxX + 1.5f &&
        position.y >= FloorY &&
        position.z >= CorridorStartZ + 1 && position.z < CorridorEndZ;

    public static bool IsShopGap(int nextWall, float z) => nextWall > 0 && nextWall < Levels.Length &&
        z >= Levels[nextWall - 1].WallEndZ + 1 && z < Levels[nextWall].WallStartZ;

    public static int Health(int level, Items block)
    {
        DigThroughWall wall = Levels[level];
        if (block == wall.Rare) return 9 + level * 3;
        if (block == wall.Ore) return 5 + level * 2;
        if (block == wall.Hard) return 7 + level * 3;
        return 3 + level * 2;
    }

    public static int Reward(int level, Items block)
    {
        DigThroughWall wall = Levels[level];
        if (block == wall.Rare) return 12 + level * 4;
        if (block == wall.Ore) return 6 + level * 3;
        if (block == wall.Hard) return 3 + level * 2;
        return 1 + level;
    }

    public static bool IsResonant(Items block) =>
        block == Items.Glass || block == Items.DiamondBlock || block == Items.DiamondOre;
}

/// <summary>One continuous local corridor with solid walls and open shop gaps.</summary>
public sealed class DigThroughWallGenerator : ILocalVoxelGenerator
{
    private DigThroughBrokenBlocks brokenBlocks;

    public void UseBrokenBlocks(DigThroughBrokenBlocks mask) => brokenBlocks = mask;

    public bool TryGenerate(BlockPosition cell, int seed, out byte blockId)
    {
        blockId = (byte)Items.Empty;
        if (cell.X < DigThroughWalls.MinX - 1 || cell.X > DigThroughWalls.MaxX + 1 ||
            cell.Z < DigThroughWalls.CorridorStartZ || cell.Z > DigThroughWalls.CorridorEndZ ||
            cell.Y < DigThroughWalls.FloorY || cell.Y > DigThroughWalls.WallTopY) return true;

        if (cell.Y == DigThroughWalls.FloorY)
        {
            blockId = (byte)Items.Stone;
            return true;
        }
        bool shell = cell.X == DigThroughWalls.MinX - 1 || cell.X == DigThroughWalls.MaxX + 1 ||
                     cell.Z == DigThroughWalls.CorridorStartZ || cell.Z == DigThroughWalls.CorridorEndZ;
        if (shell)
        {
            blockId = (byte)Items.Bedrock;
            return true;
        }
        for (int i = 0; i < DigThroughWalls.Levels.Length; i++)
        {
            DigThroughWall wall = DigThroughWalls.Levels[i];
            if (cell.Z >= wall.WallStartZ && cell.Z <= wall.WallEndZ)
            {
                if (brokenBlocks != null && brokenBlocks.IsBroken(cell)) return true;
                uint hash = Hash(cell, seed);
                int roll = (int)(hash % 100);
                blockId = (byte)(roll < 70 ? wall.Primary : roll < 87 ? wall.Hard :
                    roll < 97 ? wall.Ore : wall.Rare);
                return true;
            }
        }
        return true;
    }

    private static uint Hash(BlockPosition cell, int seed)
    {
        unchecked
        {
            uint value = (uint)seed ^ (uint)(cell.X * 73856093) ^
                (uint)(cell.Y * 19349663) ^ (uint)(cell.Z * 83492791);
            value ^= value >> 16;
            value *= 0x7feb352d;
            value ^= value >> 15;
            value *= 0x846ca68b;
            return value ^ (value >> 16);
        }
    }
}

/// <summary>Updates the old floor, ceiling and arena caps as saved chunks stream in.</summary>
public sealed class DigThroughCorridorRepair
{
    private readonly World world;
    private readonly int[] rowCursors;

    public DigThroughCorridorRepair(World targetWorld)
    {
        world = targetWorld;
        rowCursors = new int[DigThroughWalls.CorridorEndZ - DigThroughWalls.CorridorStartZ + 1];
    }

    public void Tick()
    {
        const int budgetPerFrame = 128;
        int budget = budgetPerFrame;
        int width = DigThroughWalls.MaxX - DigThroughWalls.MinX + 3;
        for (int row = 0; row < rowCursors.Length && budget > 0; row++)
        {
            int z = DigThroughWalls.CorridorStartZ + row;
            int gap = ShopGapAt(z);
            int cellsPerRow = width * (gap >= 0 ? DigThroughWalls.WallTopY - DigThroughWalls.FloorY + 2 : 2);
            while (rowCursors[row] < cellsPerRow && budget > 0)
            {
                int offset = rowCursors[row];
                int x = DigThroughWalls.MinX - 1 + offset % width;
                int layer = offset / width;
                int y = layer == 0 ? DigThroughWalls.FloorY :
                    layer == 1 ? DigThroughWalls.WallTopY + 1 : DigThroughWalls.FloorY + layer - 1;
                var position = new Vector3Int(x, y, z);
                Chunk chunk = world.GetChunkFromVector3(position);
                if (chunk == null || !chunk.IsVoxelMapPopulated) break;
                ushort current = world.GetVoxel(position);
                if (layer == 0 && (current == (ushort)Items.Empty || current == (ushort)Items.Bedrock))
                    chunk.EditVoxelWithState(position, Items.Stone, 0, false);
                else if (layer == 1 && current == (ushort)Items.Bedrock)
                    chunk.EditVoxelWithState(position, Items.Empty, 0, false);
                else if (layer >= 2 && (x == DigThroughWalls.MinX - 1 || x == DigThroughWalls.MaxX + 1) &&
                    current == (ushort)Items.Empty)
                    chunk.EditVoxelWithState(position, Items.Bedrock, 0, false);
                else if (layer >= 2 && x >= DigThroughWalls.MinX && x <= DigThroughWalls.MaxX &&
                    (z == DigThroughWalls.Levels[gap].SpawnZ + 27 ||
                     z == DigThroughWalls.Levels[gap + 1].SpawnZ - 4) && current == (ushort)Items.Bedrock)
                    chunk.EditVoxelWithState(position, Items.Empty, 0, false);
                rowCursors[row]++;
                budget--;
            }
        }
    }

    private static int ShopGapAt(int z)
    {
        for (int gap = 0; gap + 1 < DigThroughWalls.Levels.Length; gap++)
            if (z > DigThroughWalls.Levels[gap].WallEndZ &&
                z < DigThroughWalls.Levels[gap + 1].WallStartZ) return gap;
        return -1;
    }
}
#endif
