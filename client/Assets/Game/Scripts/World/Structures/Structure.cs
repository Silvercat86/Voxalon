using System.Collections.Generic;
using UnityEngine;

public static class Structure
{
    public static void MakeTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        switch (tree.TreeType)
        {
            case TreeType.Oak:
                MakeOakTree(position, voxelMods, tree);
                break;
            case TreeType.Birch:
                MakeBirchTree(position, voxelMods, tree);
                break;
            case TreeType.Pine:
                MakePineTree(position, voxelMods, tree);
                break;
            case TreeType.Palm:
                MakePalmTree(position, voxelMods, tree);
                break;
            case TreeType.Fir:
                MakeFirTree(position, voxelMods, tree);
                break;
            case TreeType.Jungle:
                MakeJungleTree(position, voxelMods, tree);
                break;
            case TreeType.DarkOak:
                MakeDarkOakTree(position, voxelMods, tree);
                break;
            case TreeType.Cactus:
                MakeCactus(position, voxelMods, tree);
                break;
            case TreeType.MiceliumBirch:
                MakeMiceliumBirch(position, voxelMods, tree);
                break;
            case TreeType.MiceliumOak:
                MakeMiceliumOak(position, voxelMods, tree);
                break;
        }



        



        
    }

    private static void MakeMiceliumOak(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        int leafRadius = 2;
        int crownHeight = 3;
        float density = 1f;

        for (int y = -1; y <= crownHeight; y++)
        {
            for (int x = -leafRadius; x <= leafRadius; x++)
            {
                for (int z = -leafRadius; z <= leafRadius; z++)
                {
                    float dist = Mathf.Sqrt(x * x + z * z) + y * 0.5f;

                    if (dist <= leafRadius + 0.5f && Random.value < density)
                    {
                        Vector3Int leafPos = new Vector3Int(top.x + x, top.y + y, top.z + z);
                        voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
                    }
                }
            }
        }
    }

    private static void MakeMiceliumBirch(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        int leafRadius = 2;
        int crownHeight = 3;
        float density = 1f;

        for (int y = -1; y <= crownHeight; y++)
        {
            for (int x = -leafRadius; x <= leafRadius; x++)
            {
                for (int z = -leafRadius; z <= leafRadius; z++)
                {
                    float dist = Mathf.Sqrt(x * x + z * z) + y * 0.5f;

                    if (dist <= leafRadius + 0.5f && Random.value < density)
                    {
                        Vector3Int leafPos = new Vector3Int(top.x + x, top.y + y, top.z + z);
                        voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
                    }
                }
            }
        }
    }

    private static void MakeCactus(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }
    }

    private static void MakeDarkOakTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        int leafRadius = 2;
        int crownHeight = 3;
        float density = 1f;

        for (int y = -1; y <= crownHeight; y++)
        {
            for (int x = -leafRadius; x <= leafRadius; x++)
            {
                for (int z = -leafRadius; z <= leafRadius; z++)
                {
                    float dist = Mathf.Sqrt(x * x + z * z) + y * 0.5f;

                    if (dist <= leafRadius + 0.5f && Random.value < density)
                    {
                        Vector3Int leafPos = new Vector3Int(top.x + x, top.y + y, top.z + z);
                        voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
                    }
                }
            }
        }



    }


    private static void MakeJungleTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);



        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }
    }

    private static void MakeFirTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight);

        for (int i = 0; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        int leafTop = (int)position.y + height;
        int leafBottom = (int)position.y + 4;

        int layer = 0;
        for (int y = leafTop; y >= leafBottom; y--)
        {
            int radius = layer / 2;
            if (layer % 2 == 1)
                radius = Mathf.Max(0, radius - 1);

            for (int x = -radius; x <= radius; x++)
            {
                for (int z = -radius; z <= radius; z++)
                {
                    if (x == 0 && z == 0) continue;

                    if (Mathf.Abs(x) + Mathf.Abs(z) <= radius + 1)
                    {
                        voxelMods.Enqueue(new VoxelMod(new Vector3(position.x + x, y, position.z + z), tree.LeavesBlock));
                    }
                }
            }

            
            if (y == leafTop - 1 || y == leafTop - 3)
            {
                Vector3 center = new Vector3(position.x, y, position.z);
                voxelMods.Enqueue(new VoxelMod(center + Vector3.left, tree.LeavesBlock));
                voxelMods.Enqueue(new VoxelMod(center + Vector3.right, tree.LeavesBlock));
                voxelMods.Enqueue(new VoxelMod(center + Vector3.forward, tree.LeavesBlock));
                voxelMods.Enqueue(new VoxelMod(center + Vector3.back, tree.LeavesBlock));
            }

            layer++;
        }

        voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, leafTop, position.z), tree.LeavesBlock));
    }

    private static void MakePalmTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);
        Vector3Int currentPos = new Vector3Int((int)position.x, (int)position.y, (int)position.z);

        Vector2Int horizontalStep = Vector2Int.zero;
        int verticalSegmentLength = Random.Range(2, 4);
        int verticalStepsRemaining = verticalSegmentLength;

        for (int i = 1; i < height; i++)
        {
            currentPos.y += 1;
            verticalStepsRemaining--;

            if (verticalStepsRemaining == 0)
            {
                int axisChoice = Random.Range(0, 2); // 0 или 1

                int dx = 0;
                int dz = 0;

                int shift = Random.value < 0.5f ? -1 : 1;

                if (axisChoice == 0)
                    dx = shift;
                else
                    dz = shift;

                horizontalStep.x += dx;
                horizontalStep.y += dz;

                horizontalStep.x = Mathf.Clamp(horizontalStep.x, -1, 1);
                horizontalStep.y = Mathf.Clamp(horizontalStep.y, -1, 1);

                currentPos.x += horizontalStep.x;
                currentPos.z += horizontalStep.y;

                verticalSegmentLength = Random.Range(2, 4);
                verticalStepsRemaining = verticalSegmentLength;
            }

            voxelMods.Enqueue(new VoxelMod(currentPos, tree.TrunkBlock));
        }

        Vector3Int top = currentPos;

        Vector3Int[] leafDirs = new Vector3Int[]
        {
        new Vector3Int(1, 0, 0),
        new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 0, 1),
        new Vector3Int(0, 0, -1)
        };

        foreach (var dir in leafDirs)
        {
            Vector3Int leafPos = top;

            for (int i = 1; i <= 3; i++)
            {
                leafPos += dir;

                voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));

                if (i <= 2)
                {
                    Vector3Int sideDir = new Vector3Int(-dir.z, 0, dir.x);
                    voxelMods.Enqueue(new VoxelMod(leafPos + sideDir, tree.LeavesBlock));
                    voxelMods.Enqueue(new VoxelMod(leafPos - sideDir, tree.LeavesBlock));
                }

                if (i >= 2)
                    leafPos.y -= 1;
            }
        }

        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                Vector3Int leafPos = new Vector3Int(top.x + dx, top.y+1, top.z + dz);
                voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
            }
        }

    }

    private static void MakePineTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);



        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }
    }

    private static void MakeBirchTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        int leafRadius = 2;
        int crownHeight = 3;
        float density = 1f;

        for (int y = -1; y <= crownHeight; y++)
        {
            for (int x = -leafRadius; x <= leafRadius; x++)
            {
                for (int z = -leafRadius; z <= leafRadius; z++)
                {
                    float dist = Mathf.Sqrt(x * x + z * z) + y * 0.5f;

                    if (dist <= leafRadius + 0.5f && Random.value < density)
                    {
                        Vector3Int leafPos = new Vector3Int(top.x + x, top.y + y, top.z + z);
                        voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
                    }
                }
            }
        }
        //int height = Random.Range(tree.minTrunkHeight, tree.maxTrunkHeight + 1);

        //for (int i = 1; i < height; i++)
        //{
        //    voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.trunkBlock));
        //}

        //Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        //int crownBottomOffset = -3;
        //int crownHeight = 4;
        //int baseRadius = 2;
        //float density = 0.85f;

        //for (int y = 0; y < crownHeight; y++)
        //{
        //    int layerY = top.y + crownBottomOffset + y;
        //    int radius = baseRadius - Mathf.Abs(y - 1);

        //    for (int x = -radius; x <= radius; x++)
        //    {
        //        for (int z = -radius; z <= radius; z++)
        //        {
        //            if (Mathf.Abs(x) + Mathf.Abs(z) <= radius + 1)
        //            {
        //                if (x == 0 && z == 0 && y != crownHeight - 1)
        //                    continue;

        //                if (Random.value < density)
        //                {
        //                    Vector3Int leafPos = new Vector3Int(top.x + x, layerY, top.z + z);
        //                    voxelMods.Enqueue(new VoxelMod(leafPos, tree.leavesBlock));
        //                }
        //            }
        //        }
        //    }
        //}
    }

    private static void MakeOakTree(Vector3 position, Queue<VoxelMod> voxelMods, ITreeDefinition tree)
    {
        int height = Random.Range(tree.MinTrunkHeight, tree.MaxTrunkHeight + 1);

        for (int i = 1; i < height; i++)
        {
            voxelMods.Enqueue(new VoxelMod(new Vector3(position.x, position.y + i, position.z), tree.TrunkBlock));
        }

        Vector3Int top = new Vector3Int((int)position.x, (int)position.y + height, (int)position.z);

        int leafRadius = 2; 
        int crownHeight = 3; 
        float density = 1f; 

        for (int y = -1; y <= crownHeight; y++)
        {
            for (int x = -leafRadius; x <= leafRadius; x++)
            {
                for (int z = -leafRadius; z <= leafRadius; z++)
                {
                    float dist = Mathf.Sqrt(x * x + z * z) + y * 0.5f; 

                    if (dist <= leafRadius + 0.5f && Random.value < density)
                    {
                        Vector3Int leafPos = new Vector3Int(top.x + x, top.y + y, top.z + z);
                        voxelMods.Enqueue(new VoxelMod(leafPos, tree.LeavesBlock));
                    }
                }
            }
        }


        
    }
}


public enum TreeType
{
    Oak,
    Birch,
    Pine,
    Palm,
    Fir,
    Jungle,
    DarkOak,
    Cactus,
    MiceliumBirch,
    MiceliumOak

}
