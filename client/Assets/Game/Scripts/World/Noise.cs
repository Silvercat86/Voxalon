using UnityEngine;

public static class Noise
{
    public static float Get2DPerlin(Vector2 position, float offset, float scale)
    {
        return Mathf.PerlinNoise((position.x + 0.1f) / VoxelData.ChunkWidth * scale + offset, (position.y + 0.1f) / VoxelData.ChunkWidth * scale + offset);
    }

    public static bool Get3DPerlin(Vector3 position, float offset, float scale, float threshold)
    {
        float x = (position.x + offset + 0.1f) * scale;
        float y = (position.y + offset + 0.1f) * scale;
        float z = (position.z + offset + 0.1f) * scale;

        float ab = Mathf.PerlinNoise(x, y);
        float bc = Mathf.PerlinNoise(y, z);
        float ac = Mathf.PerlinNoise(x, z);
        float ba = Mathf.PerlinNoise(y, x);
        float cb = Mathf.PerlinNoise(z, y);
        float ca = Mathf.PerlinNoise(z, x);

        return (ab + bc + ac + ba + cb + ca) / 6 > threshold;
    }

    public static int[,] GenerateBiomeMap(int mapWidth, int mapHeight, int seed, int biomesGrid, int biomesNum, float noiseMult, float noiseDist)
    {
        int[,] biomesMap = new int[mapWidth, mapHeight];
        System.Random prng = new System.Random(seed);

        float offsetX = prng.Next(-100000, 100000);
        float offsetY = prng.Next(-100000, 100000);

        for (int x = 0; x < mapWidth; x++)
        {
            for (int y = 0; y < mapHeight; y++)
            {
                int gridX = (int)Mathf.Floor(x / biomesGrid);
                int gridY = (int)Mathf.Floor(y / biomesGrid);

                if (x / biomesGrid - gridX > 0.5f)
                    gridX -= 2;
                else
                    gridX -= 1;

                if (y / biomesGrid - gridY > 0.5f)
                    gridY -= 2;
                else
                    gridY -= 1;

                int closest = 0;
                int closestDist = int.MaxValue;

                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int localSeed = (seed + (gridX + i) * 1000 + (gridY + j)) % int.MaxValue;
                        System.Random localPrng = new System.Random(localSeed);

                        int biomeX = localPrng.Next(0, biomesGrid);
                        int biomeY = localPrng.Next(0, biomesGrid);

                        int dist = ((gridX + i) * biomesGrid + biomeX - x) * ((gridX + i) * biomesGrid + biomeX - x) +
                                   ((gridY + j) * biomesGrid + biomeY - y) * ((gridY + j) * biomesGrid + biomeY - y);

                        dist += (int)(Mathf.PerlinNoise(
                            noiseDist * ((gridX + i) * biomesGrid + biomeX - x + offsetX) / 100f,
                            noiseDist * ((gridY + j) * biomesGrid + biomeY - y + offsetY) / 100f) * noiseMult);

                        if (dist < closestDist)
                        {
                            closestDist = dist;
                            closest = i * 4 + j;
                        }
                    }
                }

                int biomeSeed = (seed + (gridX + closest / 4) * 1000 + (gridY + closest % 4)) % int.MaxValue;
                System.Random biomePrng = new System.Random(biomeSeed);
                biomesMap[x, y] = biomePrng.Next(0, biomesNum);
            }
        }

        return biomesMap;
    }
    public static int GetBiomeAt(
    int x,
    int z,
    int seed,
    int biomesGrid,
    int biomesNum,
    float noiseMult,
    float noiseDist
)
    {
        System.Random prng = new System.Random(seed);
        float offsetX = prng.Next(-100000, 100000);
        float offsetZ = prng.Next(-100000, 100000);

        int gridX = Mathf.FloorToInt((float)x / biomesGrid);
        int gridZ = Mathf.FloorToInt((float)z / biomesGrid);

        if ((float)x / biomesGrid - gridX > 0.5f)
            gridX -= 2;
        else
            gridX -= 1;

        if ((float)z / biomesGrid - gridZ > 0.5f)
            gridZ -= 2;
        else
            gridZ -= 1;

        int closest = 0;
        int closestDist = int.MaxValue;

        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                int localSeed =
                    (seed + (gridX + i) * 1000 + (gridZ + j)) % int.MaxValue;

                System.Random localPrng = new System.Random(localSeed);

                int biomeX = localPrng.Next(0, biomesGrid);
                int biomeZ = localPrng.Next(0, biomesGrid);

                int px = (gridX + i) * biomesGrid + biomeX;
                int pz = (gridZ + j) * biomesGrid + biomeZ;

                int dist =
                    (px - x) * (px - x) +
                    (pz - z) * (pz - z);

                dist += (int)(
                    Mathf.PerlinNoise(
                        noiseDist * (px - x + offsetX) / 100f,
                        noiseDist * (pz - z + offsetZ) / 100f
                    ) * noiseMult
                );

                if (dist < closestDist)
                {
                    closestDist = dist;
                    closest = i * 4 + j;
                }
            }
        }

        int biomeSeed =
            (seed + (gridX + closest / 4) * 1000 + (gridZ + closest % 4))
            % int.MaxValue;

        System.Random biomePrng = new System.Random(biomeSeed);
        return biomePrng.Next(0, biomesNum);
    }

}
