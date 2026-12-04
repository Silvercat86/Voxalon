using UnityEngine;

// Keep constants and axis order in sync with MinecraftBackend/src/drop-motion.ts.
public static class DropMotionRules
{
    public struct State
    {
        public Vector3 Position, Velocity;
        public bool Resting;
    }

    private static float Q(float value) => Mathf.Floor(value * 4096f + .5f) / 4096f;

    private static bool Solid(World world, int x, int y, int z)
    {
        if (world == null) return false;
        byte id = VoxelUtils.GetBlockID(world.GetVoxel(new Vector3Int(x, y, z)));
        return id != 0 && (!BlockRegistry.Types.TryGetValue((Items)id, out var block) ||
                           (block.Category != BlockCategory.Plant && block.Category != BlockCategory.Water &&
                            block.Category != BlockCategory.Lava));
    }

    private static bool Collides(World world, Vector3 p)
    {
        for (int xi = -1; xi <= 1; xi += 2)
        for (int yi = -1; yi <= 1; yi += 2)
        for (int zi = -1; zi <= 1; zi += 2)
            if (Solid(world, Mathf.FloorToInt(p.x + xi * .125f),
                Mathf.FloorToInt(p.y + yi * .125f), Mathf.FloorToInt(p.z + zi * .125f))) return true;
        return false;
    }

    private static bool MoveAxis(World world, ref Vector3 p, int axis, float distance)
    {
        if (distance == 0) return false;
        int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(distance) / .2f));
        float increment = distance / steps;
        for (int i = 0; i < steps; i++)
        {
            Vector3 candidate = p;
            candidate[axis] += increment;
            if (Collides(world, candidate)) return true;
            p = candidate;
        }
        return false;
    }

    public static State Step(State current, World world)
    {
        if (current.Resting) return current;
        var next = current;
        // Match Minecraft item gravity and air drag, as in the server step.
        next.Velocity.y = Q(next.Velocity.y - .04f);
        bool hitY = MoveAxis(world, ref next.Position, 1, next.Velocity.y);
        next.Velocity.y = hitY ? 0 : Q(next.Velocity.y * .98f);
        if (MoveAxis(world, ref next.Position, 0, next.Velocity.x)) next.Velocity.x = 0;
        if (MoveAxis(world, ref next.Position, 2, next.Velocity.z)) next.Velocity.z = 0;
        float friction = hitY && current.Velocity.y <= 0 ? .6f * .98f : .98f;
        next.Velocity.x = Mathf.Abs(next.Velocity.x) < .005f ? 0 : Q(next.Velocity.x * friction);
        next.Velocity.z = Mathf.Abs(next.Velocity.z) < .005f ? 0 : Q(next.Velocity.z * friction);
        next.Position = new Vector3(Q(next.Position.x), Q(next.Position.y), Q(next.Position.z));
        next.Resting = hitY && next.Velocity.x == 0 && next.Velocity.z == 0;
        return next;
    }
}
