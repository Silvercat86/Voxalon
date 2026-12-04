using System;
using UnityEngine;

public interface ICraftingStationAvailability
{
    bool CanUseCraftingStation(string station);
}

public static class CraftingStationAvailability
{
    public static bool CanUse(World world, string station)
    {
        if (string.IsNullOrWhiteSpace(station) ||
            string.Equals(station, "inventory", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(station, "crafting_table", StringComparison.OrdinalIgnoreCase) ||
            world == null || world.Player == null) return false;

        Vector3 eye = world.Player.position + Vector3.up * 1.62f;
        Vector3Int origin = Vector3Int.FloorToInt(eye);
        const float reachSquared = 8.5f * 8.5f;
        for (int x = origin.x - 8; x <= origin.x + 8; x++)
        for (int y = origin.y - 8; y <= origin.y + 8; y++)
        for (int z = origin.z - 8; z <= origin.z + 8; z++)
        {
            var position = new Vector3Int(x, y, z);
            if (VoxelUtils.GetBlockID(world.GetVoxel(position)) != (byte)Items.CraftingTable)
                continue;
            Vector3 delta = (Vector3)position + Vector3.one * .5f - eye;
            if (delta.sqrMagnitude <= reachSquared) return true;
        }
        return false;
    }
}
