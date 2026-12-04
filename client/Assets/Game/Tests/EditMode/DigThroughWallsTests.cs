using System.Collections.Generic;
using NUnit.Framework;

namespace MineOnline.Tests
{
    public sealed class DigThroughWallsTests
    {
        private sealed class MemoryStore : ILocalSessionStore
        {
            private readonly Dictionary<string, string> values = new Dictionary<string, string>();
            public bool HasKey(string key) => values.ContainsKey(key);
            public int GetInt(string key, int fallback = 0) => fallback;
            public string GetString(string key) => values[key];
            public void SetInt(string key, int value) => values[key] = value.ToString();
            public void SetString(string key, string value) => values[key] = value;
            public void DeleteKey(string key) => values.Remove(key);
            public void Save() { }
        }

        [Test]
        public void ThreeWalls_ShareOneCorridorAndAreDeterministic()
        {
            var generator = new DigThroughWallGenerator();
            Assert.That(DigThroughWalls.Levels.Length, Is.EqualTo(3));
            for (int wall = 0; wall < DigThroughWalls.Levels.Length; wall++)
            {
                DigThroughWall level = DigThroughWalls.Levels[wall];
                var floor = new BlockPosition(800, DigThroughWalls.FloorY, level.WallStartZ);
                var front = new BlockPosition(800, DigThroughWalls.FloorY + 1, level.SpawnZ);
                var block = new BlockPosition(800, DigThroughWalls.FloorY + 1, level.WallStartZ);
                var exit = new BlockPosition(800, DigThroughWalls.FloorY + 1, level.ExitZ);
                Assert.That(generator.TryGenerate(floor, 42, out byte floorId), Is.True);
                Assert.That(floorId, Is.EqualTo((byte)Items.Stone));
                Assert.That(generator.TryGenerate(new BlockPosition(800, DigThroughWalls.WallTopY + 1,
                    level.WallStartZ), 42, out byte sky), Is.True);
                Assert.That(sky, Is.EqualTo((byte)Items.Empty));
                Assert.That(generator.TryGenerate(front, 42, out byte frontId), Is.True);
                Assert.That(frontId, Is.EqualTo((byte)Items.Empty));
                Assert.That(generator.TryGenerate(block, 42, out byte blockId), Is.True);
                Assert.That(blockId, Is.Not.EqualTo((byte)Items.Empty));
                Assert.That(generator.TryGenerate(block, 42, out byte again), Is.True);
                Assert.That(again, Is.EqualTo(blockId));
                Assert.That(DigThroughWalls.WallAt(block), Is.EqualTo(wall));
                Assert.That(DigThroughWalls.WallAt(exit), Is.EqualTo(-1));
                Assert.That(DigThroughWalls.Health(wall, (Items)blockId), Is.GreaterThan(0));
                Assert.That(DigThroughWalls.Reward(wall, (Items)blockId), Is.GreaterThan(0));
            }
            for (int wall = 1; wall < DigThroughWalls.Levels.Length; wall++)
            {
                int gapStart = DigThroughWalls.Levels[wall - 1].WallEndZ + 1;
                int gapEnd = DigThroughWalls.Levels[wall].WallStartZ - 1;
                foreach (int z in new[] { gapStart, DigThroughWalls.Levels[wall - 1].SpawnZ + 27,
                             DigThroughWalls.Levels[wall].SpawnZ - 4, gapEnd })
                {
                    Assert.That(DigThroughWalls.IsShopGap(wall, z + .5f), Is.True);
                    Assert.That(generator.TryGenerate(new BlockPosition(800, 99, z), 42, out byte air), Is.True);
                    Assert.That(air, Is.EqualTo((byte)Items.Empty));
                    Assert.That(generator.TryGenerate(new BlockPosition(800, DigThroughWalls.FloorY, z),
                        42, out byte floor), Is.True);
                    Assert.That(floor, Is.EqualTo((byte)Items.Stone));
                    Assert.That(generator.TryGenerate(new BlockPosition(800,
                        DigThroughWalls.WallTopY + 1, z), 42, out byte sky), Is.True);
                    Assert.That(sky, Is.EqualTo((byte)Items.Empty));
                }
            }
        }

        [Test]
        public void Resonance_OnlyChainsThroughCrystalMaterial()
        {
            Assert.That(DigThroughWalls.IsResonant(Items.Glass), Is.True);
            Assert.That(DigThroughWalls.IsResonant(Items.DiamondBlock), Is.True);
            Assert.That(DigThroughWalls.IsResonant(Items.DiamondOre), Is.True);
            Assert.That(DigThroughWalls.IsResonant(Items.GoldOre), Is.False);
            Assert.That(DigThroughWalls.IsResonant(Items.Stone), Is.False);
        }

        [Test]
        public void BrokenMask_RoundTripsOnlyMineableCells()
        {
            var mask = new DigThroughBrokenBlocks();
            var first = new BlockPosition(800, 99, DigThroughWalls.Levels[0].WallStartZ);
            var last = new BlockPosition(800, DigThroughWalls.WallTopY,
                DigThroughWalls.Levels[2].WallEndZ);
            var floor = new BlockPosition(800, DigThroughWalls.FloorY, first.Z);
            Assert.That(mask.MarkBroken(first), Is.True);
            Assert.That(mask.MarkBroken(last), Is.True);
            Assert.That(mask.MarkBroken(floor), Is.False);
            Assert.That(DigThroughBrokenBlocks.TryDecode(mask.Encode(), out DigThroughBrokenBlocks restored), Is.True);
            Assert.That(restored.IsBroken(first), Is.True);
            Assert.That(restored.IsBroken(last), Is.True);
            Assert.That(restored.IsBroken(new BlockPosition(801, 99, first.Z)), Is.False);

            var generator = new DigThroughWallGenerator();
            generator.UseBrokenBlocks(restored);
            Assert.That(generator.TryGenerate(first, 42, out byte removed), Is.True);
            Assert.That(removed, Is.EqualTo((byte)Items.Empty));
            Assert.That(generator.TryGenerate(floor, 42, out byte ground), Is.True);
            Assert.That(ground, Is.EqualTo((byte)Items.Stone));
        }

        [Test]
        public void LegacyChunk_MigratesBrokenWallCellBeforeDeletingSnapshot()
        {
            var store = new MemoryStore();
            var cell = new BlockPosition(800, 100, DigThroughWalls.Levels[0].WallStartZ);
            int width = VoxelData.ChunkWidth;
            int chunkX = cell.X / width;
            int chunkZ = cell.Z / width;
            var voxels = new ushort[width, VoxelData.ChunkHeight, width];
            for (int y = 0; y < VoxelData.ChunkHeight; y++)
            for (int x = 0; x < width; x++)
            for (int z = 0; z < width; z++)
                voxels[x, y, z] = (ushort)Items.Stone;
            voxels[cell.X % width, cell.Y, cell.Z % width] = (ushort)Items.Empty;
            string chunkKey = $"Chunk{chunkX}_{chunkZ}";
            store.SetString(chunkKey, Chunk.EncodeSavedVoxelMap(voxels));

            Assert.That(DigThroughBrokenBlocks.TryLoadOrMigrate(store, out DigThroughBrokenBlocks mask), Is.True);
            Assert.That(mask.IsBroken(cell), Is.True);
            Assert.That(mask.IsBroken(new BlockPosition(cell.X + 1, cell.Y, cell.Z)), Is.False);
            Assert.That(store.HasKey(DigThroughBrokenBlocks.SaveKey), Is.True);
            Assert.That(store.HasKey(chunkKey), Is.False);
        }
    }
}
