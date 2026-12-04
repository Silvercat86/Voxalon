using System;
using UnityEngine;

// Each feature is seeded at its source chunk/region. Replaying nearby sources makes
// both halves of a border identical regardless of chunk generation order.
public static class UndergroundGenerator
{
    private const int ChunkWidth = 16;
    private const int CaveRegionWidth = 64;
    private const float MaximumCaveReach = 78f;

    public static void ApplyOres(ushort[,,] map, int chunkX, int chunkZ, int seed,
        Func<int, int, RuntimeBiome> sourceBiome)
    {
        int originX = chunkX * ChunkWidth;
        int originZ = chunkZ * ChunkWidth;
        for (int sourceX = chunkX - 1; sourceX <= chunkX + 1; sourceX++)
        for (int sourceZ = chunkZ - 1; sourceZ <= chunkZ + 1; sourceZ++)
        {
            RuntimeBiome biome = sourceBiome(sourceX, sourceZ);
            if (biome == null) continue;

            for (int oreIndex = 0; oreIndex < biome.Lodes.Length; oreIndex++)
            {
                RuntimeLode lode = biome.Lodes[oreIndex];
                var random = new FeatureRandom(seed, sourceX, sourceZ, 0x4F5245u + (uint)lode.Block);
                for (int attempt = 0; attempt < lode.AttemptsPerChunk; attempt++)
                {
                    float x = sourceX * ChunkWidth + random.NextInt(ChunkWidth) + 0.5f;
                    float y = lode.MinHeight + random.NextInt(lode.MaxHeight - lode.MinHeight + 1) + 0.5f;
                    float z = sourceZ * ChunkWidth + random.NextInt(ChunkWidth) + 0.5f;
                    float angle = random.NextFloat() * Mathf.PI * 2f;
                    float dx = Mathf.Cos(angle) * 0.8f;
                    float dz = Mathf.Sin(angle) * 0.8f;
                    float dy = (random.NextFloat() - 0.5f) * 0.35f;

                    for (int step = 0; step < lode.VeinLength; step++)
                    {
                        float taper = Mathf.Sin((step + 1f) * Mathf.PI / (lode.VeinLength + 1f));
                        float radius = 0.75f + 0.5f * taper;
                        PlaceOreSphere(map, originX, originZ, lode, x, y, z, radius);
                        x += dx + (random.NextFloat() - 0.5f) * 0.3f;
                        y += dy + (random.NextFloat() - 0.5f) * 0.2f;
                        z += dz + (random.NextFloat() - 0.5f) * 0.3f;
                    }
                }
            }
        }
    }

    private static void PlaceOreSphere(ushort[,,] map, int originX, int originZ, RuntimeLode lode,
        float centerX, float centerY, float centerZ, float radius)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(centerX - radius) - originX);
        int maxX = Mathf.Min(ChunkWidth - 1, Mathf.FloorToInt(centerX + radius) - originX);
        int minZ = Mathf.Max(0, Mathf.FloorToInt(centerZ - radius) - originZ);
        int maxZ = Mathf.Min(ChunkWidth - 1, Mathf.FloorToInt(centerZ + radius) - originZ);
        if (minX > maxX || minZ > maxZ) return;
        int minY = Mathf.Max(1, Mathf.Max(lode.MinHeight, Mathf.FloorToInt(centerY - radius)));
        int maxY = Mathf.Min(VoxelData.ChunkHeight - 1, Mathf.Min(lode.MaxHeight, Mathf.FloorToInt(centerY + radius)));
        float radiusSquared = radius * radius;

        for (int x = minX; x <= maxX; x++)
        for (int z = minZ; z <= maxZ; z++)
        for (int y = minY; y <= maxY; y++)
        {
            float ox = originX + x + 0.5f - centerX;
            float oy = y + 0.5f - centerY;
            float oz = originZ + z + 0.5f - centerZ;
            if (ox * ox + oy * oy + oz * oz <= radiusSquared && map[x, y, z] == (ushort)Items.Stone)
                map[x, y, z] = (ushort)lode.Block;
        }
    }

    public static void ApplyCaves(ushort[,,] map, float[,] terrainMap, int chunkX, int chunkZ, int seed)
    {
        int originX = chunkX * ChunkWidth;
        int originZ = chunkZ * ChunkWidth;
        int regionX = FloorDiv(originX, CaveRegionWidth);
        int regionZ = FloorDiv(originZ, CaveRegionWidth);
        // A fork can extend into a second neighboring region. Replay those sources
        // for every chunk so the same cave crosses chunk borders without seams.
        for (int sourceX = regionX - 2; sourceX <= regionX + 2; sourceX++)
        for (int sourceZ = regionZ - 2; sourceZ <= regionZ + 2; sourceZ++)
        {
            if (sourceX < 0 || sourceZ < 0) continue;
            var densityRandom = new FeatureRandom(seed, sourceX, sourceZ, 0x43415653u);
            float density = densityRandom.NextFloat();
            int systemCount = density < 0.18f ? 0 : density < 0.48f ? 1 : density < 0.8f ? 2 : 3;
            for (int systemIndex = 0; systemIndex < systemCount; systemIndex++)
            {
                uint salt = unchecked(0x43415645u + (uint)systemIndex * 0x9E3779B9u);
                var random = new FeatureRandom(seed, sourceX, sourceZ, salt);

                float x = sourceX * CaveRegionWidth + 8 + random.NextInt(48) + 0.5f;
                bool mayOpenAtSurface = random.NextFloat() < 0.12f;
                float y = (mayOpenAtSurface ? 62 + random.NextInt(12) : 10 + random.NextInt(44)) + 0.5f;
                float z = sourceZ * CaveRegionWidth + 8 + random.NextInt(48) + 0.5f;
                // A tunnel walks at most 72 blocks from this point; distant systems
                // cannot affect this chunk and need no further simulation.
                if (x + MaximumCaveReach < originX || x - MaximumCaveReach > originX + ChunkWidth - 1 ||
                    z + MaximumCaveReach < originZ || z - MaximumCaveReach > originZ + ChunkWidth - 1)
                    continue;
                if (!mayOpenAtSurface && random.NextFloat() < 0.35f)
                {
                    float roomWidth = 3f + random.NextFloat() * 2f;
                    float roomHeight = 2.3f + random.NextFloat() * 1.5f;
                    CarveEllipsoid(map, terrainMap, originX, originZ, x, y, z,
                        roomWidth, roomHeight, mayOpenAtSurface);
                }

                int tunnelCount = 1 + (random.NextFloat() < 0.32f ? 1 : 0);
                for (int tunnel = 0; tunnel < tunnelCount; tunnel++)
                {
                    uint tunnelSalt = unchecked(salt ^ ((uint)(tunnel + 1) * 0x85EBCA6Bu));
                    var pathRandom = new FeatureRandom(seed, sourceX, sourceZ, tunnelSalt);
                    float yaw = pathRandom.NextFloat() * Mathf.PI * 2f;
                    float pitch = mayOpenAtSurface
                        ? -0.12f - pathRandom.NextFloat() * 0.16f
                        : (pathRandom.NextFloat() - 0.5f) * 0.3f;
                    float width = 1.25f + pathRandom.NextFloat() * 1.25f;
                    float heightRatio = 0.65f + pathRandom.NextFloat() * 0.5f;
                    int steps = 42 + pathRandom.NextInt(31);
                    CarveTunnel(map, terrainMap, originX, originZ, x, y, z, yaw, pitch,
                        width, heightRatio, steps, mayOpenAtSurface, true, ref pathRandom);
                }
            }
        }
    }

    private static void CarveTunnel(ushort[,,] map, float[,] terrainMap, int originX, int originZ,
        float x, float y, float z, float yaw, float pitch, float width, float heightRatio,
        int steps, bool mayOpenAtSurface, bool mayFork, ref FeatureRandom random)
    {
        int forkStep = mayFork && random.NextFloat() < 0.55f
            ? steps / 3 + random.NextInt(steps / 3) : -1;
        float yawVelocity = (random.NextFloat() - 0.5f) * 0.1f;
        float pitchVelocity = (random.NextFloat() - 0.5f) * 0.05f;

        for (int step = 0; step < steps; step++)
        {
            float taper = Mathf.Sin((step + 1f) * Mathf.PI / (steps + 1f));
            float pulse = 0.88f + 0.18f * Mathf.Sin(step * 0.21f + width * 2f);
            float radius = 0.55f + width * taper * pulse;
            CarveEllipsoid(map, terrainMap, originX, originZ, x, y, z,
                radius, radius * heightRatio, mayOpenAtSurface);

            if (step == forkStep)
            {
                float turn = 0.55f + random.NextFloat() * 0.45f;
                float branchWidth = width * (0.7f + random.NextFloat() * 0.15f);
                int remaining = steps - step;
                CarveTunnel(map, terrainMap, originX, originZ, x, y, z, yaw - turn, pitch - 0.07f,
                    branchWidth, heightRatio, remaining, mayOpenAtSurface, false, ref random);
                CarveTunnel(map, terrainMap, originX, originZ, x, y, z, yaw + turn, pitch + 0.07f,
                    branchWidth, heightRatio, remaining, mayOpenAtSurface, false, ref random);
                return;
            }

            x += Mathf.Cos(yaw) * Mathf.Cos(pitch);
            y += Mathf.Sin(pitch);
            z += Mathf.Sin(yaw) * Mathf.Cos(pitch);
            yawVelocity = yawVelocity * 0.82f + (random.NextFloat() - 0.5f) * 0.16f;
            pitchVelocity = pitchVelocity * 0.8f + (random.NextFloat() - 0.5f) * 0.08f;
            yaw += yawVelocity;
            pitch = Mathf.Clamp(pitch * 0.88f + pitchVelocity, -0.38f, 0.38f);
        }
    }

    private static void CarveEllipsoid(ushort[,,] map, float[,] terrainMap, int originX, int originZ,
        float centerX, float centerY, float centerZ, float width, float height, bool mayOpenAtSurface)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(centerX - width) - originX);
        int maxX = Mathf.Min(ChunkWidth - 1, Mathf.FloorToInt(centerX + width) - originX);
        int minZ = Mathf.Max(0, Mathf.FloorToInt(centerZ - width) - originZ);
        int maxZ = Mathf.Min(ChunkWidth - 1, Mathf.FloorToInt(centerZ + width) - originZ);
        if (minX > maxX || minZ > maxZ) return;
        int minY = Mathf.Max(3, Mathf.FloorToInt(centerY - height));
        int maxY = Mathf.Min(VoxelData.ChunkHeight - 1, Mathf.FloorToInt(centerY + height));
        if (minY > maxY) return;

        for (int x = minX; x <= maxX; x++)
        for (int z = minZ; z <= maxZ; z++)
        for (int y = minY; y <= maxY && y <= terrainMap[x, z] - (mayOpenAtSurface ? 0f : 2f); y++)
        {
            float ox = (originX + x + 0.5f - centerX) / width;
            float oy = (y + 0.5f - centerY) / height;
            float oz = (originZ + z + 0.5f - centerZ) / width;
            if (ox * ox + oy * oy + oz * oz < 1f && map[x, y, z] != (ushort)Items.Bedrock)
                map[x, y, z] = (ushort)Items.Empty;
        }
    }

    private static int FloorDiv(int value, int divisor) => value >= 0 ? value / divisor : (value - divisor + 1) / divisor;

    private struct FeatureRandom
    {
        private uint state;

        public FeatureRandom(int seed, int x, int z, uint salt)
        {
            unchecked
            {
                state = (uint)seed ^ salt;
                state = (state ^ (uint)x * 0x9E3779B9u) * 0x85EBCA6Bu;
                state = (state ^ (uint)z * 0xC2B2AE35u) * 0x27D4EB2Fu;
                if (state == 0) state = 0x6D2B79F5u;
            }
        }

        private uint Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        public int NextInt(int exclusiveMax) => (int)(Next() % (uint)exclusiveMax);
        public float NextFloat() => (Next() >> 8) * (1f / 16777216f);
    }
}
