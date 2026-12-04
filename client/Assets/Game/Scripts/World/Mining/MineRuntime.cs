using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public struct BlockChance
{
    public Items block;

    [Range(0f, 1f)]
    public float chance;
}

[Serializable]
public sealed class MineState
{
    [SerializeField] private int level;
    [SerializeField] private float refreshElapsed;
    [SerializeField] private bool hasGenerated;

    public int Level => level;
    public float RefreshElapsed => refreshElapsed;
    public bool HasGenerated => hasGenerated;

    public MineState(int level)
    {
        this.level = Mathf.Max(1, level);
    }

    public void SetLevel(int value)
    {
        level = Mathf.Max(1, value);
    }

    public void MarkGenerated()
    {
        hasGenerated = true;
    }

    public bool AdvanceRefresh(float deltaTime, float intervalSeconds)
    {
        if (deltaTime <= 0f)
            return false;

        refreshElapsed += deltaTime;
        if (refreshElapsed < intervalSeconds)
            return false;

        refreshElapsed = 0f;
        return true;
    }

    public float GetTimeToRefresh(float intervalSeconds)
    {
        return Mathf.Max(0f, intervalSeconds - refreshElapsed);
    }
}

/// <summary>
/// Runtime data and rules for a mine. This type has no scene or GameObject dependency.
/// </summary>
public sealed class MineRuntime
{
    private readonly BlockChance[] _blocks;
    private readonly float _totalChance;

    public Vector3Int Origin { get; }
    public Vector3Int Size { get; }
    public Vector3Int Right { get; }
    public Vector3Int Forward { get; }
    public Vector3Int Min { get; }
    public Vector3Int Max { get; }
    public MineState State { get; }

    public MineRuntime(
        Vector3Int anchor,
        Vector3Int size,
        Vector3Int right,
        Vector3Int forward,
        bool mirrorX,
        bool mirrorZ,
        BlockChance[] blocks,
        MineState state)
    {
        Size = size;
        Right = right;
        Forward = forward;
        _blocks = blocks ?? Array.Empty<BlockChance>();
        State = state ?? throw new ArgumentNullException(nameof(state));

        Vector3Int origin = anchor;
        if (mirrorX)
            origin -= right * (size.x - 1);
        if (mirrorZ)
            origin -= forward * (size.z - 1);

        Origin = origin;

        Vector3Int oppositeCorner =
            origin +
            right * (size.x - 1) +
            forward * (size.z - 1) +
            Vector3Int.down * (size.y - 1);

        Min = Vector3Int.Min(origin, oppositeCorner);
        Max = Vector3Int.Max(origin, oppositeCorner);

        foreach (BlockChance entry in _blocks)
            _totalChance += Mathf.Max(0f, entry.chance);
    }

    public bool Contains(Vector3 position)
    {
        Vector3Int delta = Vector3Int.FloorToInt(position) - Origin;
        int x = Mathf.FloorToInt(Vector3.Dot(delta, Right));
        int y = Mathf.FloorToInt(Vector3.Dot(delta, Vector3Int.down));
        int z = Mathf.FloorToInt(Vector3.Dot(delta, Forward));

        return
            x >= 0 && x < Size.x &&
            y >= 0 && y < Size.y &&
            z >= 0 && z < Size.z;
    }

    public List<VoxelMod> Generate(Func<float> randomValue)
    {
        if (randomValue == null)
            throw new ArgumentNullException(nameof(randomValue));

        var modifications = new List<VoxelMod>(Size.x * Size.y * Size.z);

        for (int x = 0; x < Size.x; x++)
        for (int y = 0; y < Size.y; y++)
        for (int z = 0; z < Size.z; z++)
        {
            Items block = RollBlock(randomValue());
            if (block == Items.Empty)
                continue;

            modifications.Add(new VoxelMod
            {
                Position = Origin + Right * x + Forward * z + Vector3Int.down * y,
                BlockId = block
            });
        }

        return modifications;
    }

    private Items RollBlock(float randomValue)
    {
        if (_blocks.Length == 0 || _totalChance <= 0f)
            return Items.Empty;

        float roll = Mathf.Clamp01(randomValue) * _totalChance;
        float accumulatedChance = 0f;

        foreach (BlockChance entry in _blocks)
        {
            accumulatedChance += entry.chance;
            if (roll <= accumulatedChance)
                return entry.block;
        }

        return _blocks[^1].block;
    }
}
