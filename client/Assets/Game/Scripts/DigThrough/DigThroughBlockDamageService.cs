#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System;
using System.Collections.Generic;
using UnityEngine;

public readonly struct DigThroughDamageResult
{
    public readonly bool Applied;
    public readonly bool Destroyed;
    public readonly float Progress;
    public readonly Items Block;
    public DigThroughDamageResult(bool applied, bool destroyed, float progress, Items block)
    { Applied = applied; Destroyed = destroyed; Progress = progress; Block = block; }
}

/// <summary>One damage path for normal and special strikes. Only confirmed voxel mutations grant rewards.</summary>
public sealed class DigThroughBlockDamageService
{
    private readonly World world;
    private readonly Transform player;
    private readonly Dictionary<BlockPosition, int> damage = new Dictionary<BlockPosition, int>();
    public event Action<int, BlockPosition, DigThroughDamageResult> BlockHit;
    public event Action<int, BlockPosition, Items, int> BlockDestroyed;

    public DigThroughBlockDamageService(World world, Transform player)
    { this.world = world; this.player = player; }

    public float ProgressAt(int activeWall, BlockPosition cell)
    {
        if (DigThroughWalls.WallAt(cell) != activeWall || !damage.TryGetValue(cell, out int current))
            return 0f;
        Items block = (Items)VoxelUtils.GetBlockID(world.GetVoxel(cell.ToVector3Int()));
        if (block == Items.Empty || block == Items.Bedrock) return 0f;
        return Mathf.Clamp01((float)current / DigThroughWalls.Health(activeWall, block));
    }

    public DigThroughDamageResult Hit(int activeWall, BlockPosition cell, int amount)
    {
        if (amount <= 0 || DigThroughWalls.WallAt(cell) != activeWall || player == null ||
            !BlockInteractionRules.IsWithinReach(player.position.x, player.position.y + 1.62f,
                player.position.z, cell, 8.5f)) return default;
        Vector3Int position = cell.ToVector3Int();
        Chunk chunk = world.GetChunkFromVector3(position);
        if (chunk == null) return default;
        ushort voxel = world.GetVoxel(position);
        Items block = (Items)VoxelUtils.GetBlockID(voxel);
        if (block == Items.Empty || block == Items.Bedrock) return default;
        int maximum = DigThroughWalls.Health(activeWall, block);
        damage.TryGetValue(cell, out int current);
        current = Mathf.Min(maximum, current + amount);
        if (current < maximum)
        {
            damage[cell] = current;
            var result = new DigThroughDamageResult(true, false, (float)current / maximum, block);
            BlockHit?.Invoke(activeWall, cell, result);
            return result;
        }
        damage.Remove(cell);
        chunk.EditVoxelWithState(position, Items.Empty, 0);
        if (world.GetVoxel(position) != 0) return default;
        var destroyed = new DigThroughDamageResult(true, true, 1f, block);
        BlockHit?.Invoke(activeWall, cell, destroyed);
        BlockDestroyed?.Invoke(activeWall, cell, block, DigThroughWalls.Reward(activeWall, block));
        return destroyed;
    }
}
#endif
