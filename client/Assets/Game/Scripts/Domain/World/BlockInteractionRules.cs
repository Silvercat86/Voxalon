using System;

public static class BlockInteractionRules
{
    public static float EffectiveMiningDelta(float deltaSeconds, float miningSpeed, bool efficientTool)
    {
        if (deltaSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (!efficientTool) return deltaSeconds;
        return deltaSeconds * Math.Max(1f, miningSpeed);
    }

    public static int ProgressStage(float remainingSeconds, float durationSeconds, int stageCount)
    {
        if (durationSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        if (stageCount <= 0) throw new ArgumentOutOfRangeException(nameof(stageCount));
        float progress = 1f - remainingSeconds / durationSeconds;
        int stage = (int)Math.Floor(progress * stageCount);
        return Math.Max(0, Math.Min(stageCount - 1, stage));
    }

    public static bool IsWithinReach(float originX, float originY, float originZ,
        BlockPosition block, float maximumReach)
    {
        if (maximumReach < 0f) return false;
        float dx = block.X + 0.5f - originX;
        float dy = block.Y + 0.5f - originY;
        float dz = block.Z + 0.5f - originZ;
        return dx * dx + dy * dy + dz * dz <= maximumReach * maximumReach;
    }

    public static bool BlockIntersectsPlayer(BlockPosition block, float playerX, float playerY,
        float playerZ, float halfWidth = .3f, float height = 1.8f)
    {
        return playerX + halfWidth > block.X && playerX - halfWidth < block.X + 1 &&
               playerZ + halfWidth > block.Z && playerZ - halfWidth < block.Z + 1 &&
               playerY + height > block.Y && playerY < block.Y + 1;
    }
}
