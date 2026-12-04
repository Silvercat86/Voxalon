using System;
using UnityEngine;

public static class UnityBlockCoordinates
{
    public static Vector3Int ToVector3Int(this BlockPosition value) => new Vector3Int(value.X, value.Y, value.Z);
    public static BlockPosition ToBlockPosition(this Vector3Int value) => new BlockPosition(value.x, value.y, value.z);
    public static Vector3 ToVector3(this Float3 value) => new Vector3(value.X, value.Y, value.Z);
}

public static class BlockTargetingRules
{
    public static Vector3Int ResolvePlacement(Vector3Int target, Vector3 hitPoint, Vector3 hitNormal, bool targetIsPlant)
    {
        if (!targetIsPlant) return target + Vector3Int.RoundToInt(hitNormal);
        Vector3 offset = hitPoint - (target + new Vector3(0.5f, 0.5f, 0.5f));
        offset.y = 0f;
        return Math.Abs(offset.x) > Math.Abs(offset.z)
            ? target + new Vector3Int(offset.x > 0 ? 1 : -1, 0, 0)
            : target + new Vector3Int(0, 0, offset.z > 0 ? 1 : -1);
    }
}
