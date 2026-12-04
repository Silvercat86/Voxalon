using System;

public enum BlockBreakTickStatus : byte
{
    InProgress,
    StageChanged,
    Completed,
    TargetLost
}

public sealed class BlockBreakState
{
    public bool IsActive { get; private set; }
    public BlockPosition Position { get; private set; }
    public ushort Voxel { get; private set; }
    public float DurationSeconds { get; private set; }
    public float RemainingSeconds { get; private set; }
    public int Stage { get; private set; } = -1;

    public void Begin(BlockPosition position, ushort voxel, float durationSeconds)
    {
        if (durationSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        Position = position;
        Voxel = voxel;
        DurationSeconds = durationSeconds;
        RemainingSeconds = durationSeconds;
        Stage = 0;
        IsActive = true;
    }

    public BlockBreakTickStatus Advance(float effectiveDeltaSeconds, BlockPosition currentTarget,
        bool targetExists, int stageCount, bool forceComplete = false)
    {
        if (!IsActive || !targetExists || !Position.Equals(currentTarget))
        {
            Cancel();
            return BlockBreakTickStatus.TargetLost;
        }

        int previousStage = Stage;
        RemainingSeconds = forceComplete ? 0f : Math.Max(0f, RemainingSeconds - effectiveDeltaSeconds);
        Stage = BlockInteractionRules.ProgressStage(RemainingSeconds, DurationSeconds, stageCount);
        if (RemainingSeconds <= 0f)
        {
            IsActive = false;
            return BlockBreakTickStatus.Completed;
        }
        return Stage != previousStage ? BlockBreakTickStatus.StageChanged : BlockBreakTickStatus.InProgress;
    }

    public void Cancel()
    {
        IsActive = false;
        Stage = -1;
    }
}
