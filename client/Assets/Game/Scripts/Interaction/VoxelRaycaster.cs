using UnityEngine;

// Bounds are local to one voxel. A shape may contain several boxes, so stairs
// and other partial blocks can use the same traversal as full cubes.
public readonly struct VoxelSelectionShape
{
    public static readonly VoxelSelectionShape FullCube =
        new VoxelSelectionShape(new Bounds(Vector3.one * 0.5f, Vector3.one));

    private readonly Bounds first;
    private readonly Bounds[] remaining;
    public int BoxCount { get; }

    public VoxelSelectionShape(Bounds box)
    {
        first = box;
        remaining = null;
        BoxCount = 1;
    }

    public VoxelSelectionShape(Bounds firstBox, params Bounds[] otherBoxes)
    {
        first = firstBox;
        remaining = otherBoxes;
        BoxCount = 1 + (otherBoxes?.Length ?? 0);
    }

    public Bounds GetBox(int index) => index == 0 ? first : remaining[index - 1];
}

public interface IVoxelSelectionSource
{
    bool TryGetSelectionShape(Vector3Int position, out ushort voxel, out VoxelSelectionShape shape);
}

public readonly struct VoxelRaycastHit
{
    public readonly Vector3Int Position;
    public readonly ushort Voxel;
    public readonly Vector3 Point;
    public readonly Vector3 Normal;
    public readonly float Distance;

    public VoxelRaycastHit(Vector3Int position, ushort voxel, Vector3 point, Vector3 normal, float distance)
    {
        Position = position;
        Voxel = voxel;
        Point = point;
        Normal = normal;
        Distance = distance;
    }
}

public static class VoxelRaycaster
{
    private const double DirectionEpsilon = 1e-12;
    private const double BoundaryEpsilon = 1e-9;

    public static bool Raycast(IVoxelSelectionSource source, Ray ray, float maximumDistance,
        out VoxelRaycastHit hit)
    {
        hit = default;
        if (source == null || maximumDistance <= 0f || float.IsNaN(maximumDistance) ||
            float.IsInfinity(maximumDistance) || ray.direction.sqrMagnitude < 1e-12f)
            return false;

        Vector3 direction = ray.direction.normalized;
        Vector3 origin = ray.origin;
        Vector3Int cell = new Vector3Int(
            StartingCell(origin.x, direction.x),
            StartingCell(origin.y, direction.y),
            StartingCell(origin.z, direction.z));

        int stepX = Sign(direction.x);
        int stepY = Sign(direction.y);
        int stepZ = Sign(direction.z);
        double nextX = FirstBoundaryDistance(origin.x, direction.x, cell.x, stepX);
        double nextY = FirstBoundaryDistance(origin.y, direction.y, cell.y, stepY);
        double nextZ = FirstBoundaryDistance(origin.z, direction.z, cell.z, stepZ);
        double deltaX = stepX == 0 ? double.PositiveInfinity : 1d / System.Math.Abs(direction.x);
        double deltaY = stepY == 0 ? double.PositiveInfinity : 1d / System.Math.Abs(direction.y);
        double deltaZ = stepZ == 0 ? double.PositiveInfinity : 1d / System.Math.Abs(direction.z);
        double enteredAt = 0d;

        while (enteredAt <= maximumDistance)
        {
            double leavesAt = System.Math.Min(nextX, System.Math.Min(nextY, nextZ));
            if (source.TryGetSelectionShape(cell, out ushort voxel, out VoxelSelectionShape shape) &&
                TryHitShape(origin, direction, cell, shape, enteredAt,
                    System.Math.Min(leavesAt, maximumDistance), out double distance, out Vector3 normal))
            {
                hit = new VoxelRaycastHit(cell, voxel, origin + direction * (float)distance,
                    normal, (float)distance);
                return true;
            }

            if (leavesAt > maximumDistance || double.IsInfinity(leavesAt)) break;
            if (nextX <= leavesAt + BoundaryEpsilon)
            {
                cell.x += stepX;
                nextX += deltaX;
            }
            if (nextY <= leavesAt + BoundaryEpsilon)
            {
                cell.y += stepY;
                nextY += deltaY;
            }
            if (nextZ <= leavesAt + BoundaryEpsilon)
            {
                cell.z += stepZ;
                nextZ += deltaZ;
            }
            enteredAt = leavesAt;
        }
        return false;
    }

    private static bool TryHitShape(Vector3 origin, Vector3 direction, Vector3Int cell,
        VoxelSelectionShape shape, double enteredAt, double leavesAt,
        out double bestDistance, out Vector3 bestNormal)
    {
        bestDistance = double.PositiveInfinity;
        bestNormal = Vector3.zero;
        for (int i = 0; i < shape.BoxCount; i++)
        {
            Bounds box = shape.GetBox(i);
            Vector3 min = box.min + cell;
            Vector3 max = box.max + cell;
            if (!TryHitBox(origin, direction, min, max, out double distance, out Vector3 normal) ||
                distance < enteredAt - BoundaryEpsilon || distance > leavesAt + BoundaryEpsilon ||
                distance >= bestDistance)
                continue;
            bestDistance = distance;
            bestNormal = normal;
        }
        return !double.IsInfinity(bestDistance);
    }

    private static bool TryHitBox(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max,
        out double distance, out Vector3 normal)
    {
        double near = double.NegativeInfinity;
        double far = double.PositiveInfinity;
        Vector3 nearNormal = Vector3.zero;
        Vector3 farNormal = Vector3.zero;
        if (!ClipAxis(origin.x, direction.x, min.x, max.x, Vector3.right,
                ref near, ref far, ref nearNormal, ref farNormal) ||
            !ClipAxis(origin.y, direction.y, min.y, max.y, Vector3.up,
                ref near, ref far, ref nearNormal, ref farNormal) ||
            !ClipAxis(origin.z, direction.z, min.z, max.z, Vector3.forward,
                ref near, ref far, ref nearNormal, ref farNormal) || far < 0d)
        {
            distance = 0d;
            normal = Vector3.zero;
            return false;
        }

        bool startedInside = near < 0d;
        distance = startedInside ? far : near;
        normal = startedInside ? farNormal : nearNormal;
        return distance >= 0d;
    }

    private static bool ClipAxis(double origin, double direction, double min, double max, Vector3 axis,
        ref double near, ref double far, ref Vector3 nearNormal, ref Vector3 farNormal)
    {
        if (System.Math.Abs(direction) < DirectionEpsilon)
            return origin >= min && origin <= max;

        double entry = (min - origin) / direction;
        double exit = (max - origin) / direction;
        Vector3 entryNormal = -axis;
        Vector3 exitNormal = axis;
        if (entry > exit)
        {
            (entry, exit) = (exit, entry);
            (entryNormal, exitNormal) = (exitNormal, entryNormal);
        }
        if (entry > near)
        {
            near = entry;
            nearNormal = entryNormal;
        }
        if (exit < far)
        {
            far = exit;
            farNormal = exitNormal;
        }
        return near <= far;
    }

    private static int StartingCell(float coordinate, float direction)
    {
        int cell = Mathf.FloorToInt(coordinate);
        return direction < 0f && coordinate == cell ? cell - 1 : cell;
    }

    private static int Sign(float value) => value > 0f ? 1 : value < 0f ? -1 : 0;

    private static double FirstBoundaryDistance(float origin, float direction, int cell, int step)
    {
        if (step == 0) return double.PositiveInfinity;
        return ((step > 0 ? cell + 1d : cell) - origin) / direction;
    }
}
