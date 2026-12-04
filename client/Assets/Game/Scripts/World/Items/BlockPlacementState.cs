using UnityEngine;

public static class BlockPlacementState
{
    public static byte Resolve(BlockType block, Vector3 playerPosition, Vector3Int placePosition, Vector3 hitNormal)
    {
        if (block == null) return 0;
        switch (block.PlacementMode)
        {
            case BlockPlacementMode.HorizontalFacing:
                return HorizontalFacing(playerPosition - (Vector3)placePosition);
            case BlockPlacementMode.Axis:
                return Axis(hitNormal);
            default:
                return 0;
        }
    }

    // Matches the existing Minecraft-style model rotation order used by
    // RotatingVoxelTexture: base front +Z, then 90-degree steps around Y.
    private static byte HorizontalFacing(Vector3 direction)
    {
        direction.y = 0f;
        if (Mathf.Abs(direction.x) > Mathf.Abs(direction.z))
            return direction.x >= 0f ? (byte)3 : (byte)1;
        return direction.z >= 0f ? (byte)0 : (byte)2;
    }

    // 0 = Y, 1 = X, 2 = Z. This is compact runtime state; the baked
    // blockstate database can map it to Minecraft's axis property.
    private static byte Axis(Vector3 normal)
    {
        Vector3 absolute = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
        if (absolute.x > absolute.y && absolute.x > absolute.z) return 1;
        if (absolute.z > absolute.y) return 2;
        return 0;
    }

    public static int UvQuarterTurns(BlockType block, byte state, int face)
    {
        if (block == null) return 0;
        if (block.PlacementMode == BlockPlacementMode.HorizontalFacing && (face == 2 || face == 3))
            return state & 3;
        return 0;
    }
}
