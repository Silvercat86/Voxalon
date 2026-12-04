using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MineOnline.Tests
{
    public sealed class VoxelRaycasterTests
    {
        private sealed class FakeSource : IVoxelSelectionSource
        {
            private readonly Dictionary<Vector3Int, VoxelSelectionShape> shapes = new();

            public void Add(Vector3Int position, VoxelSelectionShape shape) => shapes[position] = shape;

            public bool TryGetSelectionShape(Vector3Int position, out ushort voxel, out VoxelSelectionShape shape)
            {
                voxel = 1;
                return shapes.TryGetValue(position, out shape);
            }
        }

        [Test]
        public void FullCube_ReturnsExactFacePointAndNormal()
        {
            var source = new FakeSource();
            source.Add(new Vector3Int(4, 5, 3), VoxelSelectionShape.FullCube);

            bool found = VoxelRaycaster.Raycast(source,
                new Ray(new Vector3(4.5f, 5.5f, 1.5f), Vector3.forward), 5f, out VoxelRaycastHit hit);

            Assert.That(found, Is.True);
            Assert.That(hit.Position, Is.EqualTo(new Vector3Int(4, 5, 3)));
            Assert.That(hit.Point, Is.EqualTo(new Vector3(4.5f, 5.5f, 3f)));
            Assert.That(hit.Normal, Is.EqualTo(Vector3.back));
            Assert.That(hit.Distance, Is.EqualTo(1.5f).Within(0.0001f));
        }

        [Test]
        public void PartialShape_DoesNotBlockRayThroughEmptyHalf()
        {
            var source = new FakeSource();
            var lowerSlab = new VoxelSelectionShape(BlockPhysicsBehaviours.GetSlabBounds(0));
            source.Add(new Vector3Int(0, 0, 1), lowerSlab);
            source.Add(new Vector3Int(0, 0, 2), VoxelSelectionShape.FullCube);

            Assert.That(VoxelRaycaster.Raycast(source,
                new Ray(new Vector3(0.5f, 0.75f, 0.5f), Vector3.forward), 4f, out VoxelRaycastHit above), Is.True);
            Assert.That(above.Position, Is.EqualTo(new Vector3Int(0, 0, 2)));

            Assert.That(VoxelRaycaster.Raycast(source,
                new Ray(new Vector3(0.5f, 0.25f, 0.5f), Vector3.forward), 4f, out VoxelRaycastHit below), Is.True);
            Assert.That(below.Position, Is.EqualTo(new Vector3Int(0, 0, 1)));
            Assert.That(below.Normal, Is.EqualTo(Vector3.back));
        }

        [Test]
        public void CompoundShape_SelectsNearestOccupiedPart()
        {
            var source = new FakeSource();
            source.Add(new Vector3Int(0, 0, 1), new VoxelSelectionShape(
                new Bounds(new Vector3(0.5f, 0.25f, 0.5f), new Vector3(1f, 0.5f, 1f)),
                new Bounds(new Vector3(0.5f, 0.75f, 0.75f), new Vector3(1f, 0.5f, 0.5f))));

            Assert.That(VoxelRaycaster.Raycast(source,
                new Ray(new Vector3(0.5f, 0.75f, 0.5f), Vector3.forward), 4f, out VoxelRaycastHit hit), Is.True);
            Assert.That(hit.Position, Is.EqualTo(new Vector3Int(0, 0, 1)));
            Assert.That(hit.Point.z, Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(hit.Normal, Is.EqualTo(Vector3.back));
        }

        [Test]
        public void DoorBounds_FollowOpenStateAndUpperSegment()
        {
            var source = new FakeSource();
            Vector3Int position = new Vector3Int(0, 0, 1);
            Ray ray = new Ray(new Vector3(0.5f, 0.5f, 0.5f), Vector3.forward);

            source.Add(position, new VoxelSelectionShape(BlockPhysicsBehaviours.GetDoorBounds(0)));
            Assert.That(VoxelRaycaster.Raycast(source, ray, 3f, out VoxelRaycastHit closed), Is.True);
            Assert.That(closed.Position, Is.EqualTo(position));
            Assert.That(closed.Point.z, Is.EqualTo(1.9f).Within(0.0001f));

            source.Add(position, new VoxelSelectionShape(BlockPhysicsBehaviours.GetDoorBounds(4)));
            Assert.That(VoxelRaycaster.Raycast(source, ray, 3f, out _), Is.True,
                "The upper segment shares the closed door orientation");

            source.Add(position, new VoxelSelectionShape(BlockPhysicsBehaviours.GetDoorBounds(8)));
            Assert.That(VoxelRaycaster.Raycast(source, ray, 3f, out _), Is.False,
                "The open door occupies a perpendicular thin plane");
        }

        [Test]
        public void GridBoundaryAndReach_AreHandledWithoutSampling()
        {
            var source = new FakeSource();
            source.Add(new Vector3Int(-1, 0, 0), VoxelSelectionShape.FullCube);
            Ray ray = new Ray(new Vector3(0f, 0.5f, 0.5f), Vector3.left);

            Assert.That(VoxelRaycaster.Raycast(source, ray, 0.5f, out VoxelRaycastHit hit), Is.True);
            Assert.That(hit.Position, Is.EqualTo(new Vector3Int(-1, 0, 0)));
            Assert.That(hit.Normal, Is.EqualTo(Vector3.right));
            Assert.That(VoxelRaycaster.Raycast(source, ray, 0f, out _), Is.False);
        }

        [Test]
        public void WorldSource_UsesLoadedVoxelDataWithoutCollider()
        {
            const byte id = 253;
            Items item = (Items)id;
            bool hadType = BlockRegistry.Types.TryGetValue(item, out BlockType previousType);
            World previousWorld = World.Instance;
            var gameObject = new GameObject("VoxelSelectionWorldTest");
            try
            {
                BlockRegistry.Types[item] = new BlockType
                {
                    GetCollisionBounds = BlockPhysicsBehaviours.GetSlabBounds
                };
                World world = gameObject.AddComponent<World>();
                var chunks = (Chunk[,])typeof(World)
                    .GetField("_chunks", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(world);
                var chunk = new Chunk(new ChunkCoord(4, 4), world, false) { IsVoxelMapPopulated = true };
                chunk.VoxelMap[15, 10, 5] = id;
                chunks[4, 4] = chunk;

                Assert.That(VoxelRaycaster.Raycast(world,
                    new Ray(new Vector3(80.5f, 10.25f, 69.5f), Vector3.left), 2f, out VoxelRaycastHit hit), Is.True);
                Assert.That(hit.Position, Is.EqualTo(new Vector3Int(79, 10, 69)));
                Assert.That(hit.Normal, Is.EqualTo(Vector3.right));
                Assert.That(VoxelRaycaster.Raycast(world,
                    new Ray(new Vector3(80.5f, 10.75f, 69.5f), Vector3.left), 2f, out _), Is.False,
                    "The empty half of a slab must not be selectable");
            }
            finally
            {
                if (hadType) BlockRegistry.Types[item] = previousType;
                else BlockRegistry.Types.Remove(item);
                Object.DestroyImmediate(gameObject);
                World.Instance = previousWorld;
            }
        }
    }
}
