using UnityEngine;

public static class VoxelData
{
    public static readonly int ChunkWidth = 16;
    public static readonly int ChunkHeight = 128;
    public static readonly int WorldSizeInChunks = 100;
    public static int WorldSizeInBlocks
    {

        get { return WorldSizeInChunks * ChunkWidth; }

    }

    // Offline world is addressed from 0 to WorldSizeInBlocks; keep first spawn and respawn
    // at one shared, central position.
    public static readonly Vector3 OfflineDefaultSpawnPosition = new Vector3(
        WorldSizeInBlocks / 2f,
        100f,
        WorldSizeInBlocks / 2f);

    public static readonly int ViewDistanceInChunks = 5;


    public static readonly int TextureAtlasSizeInBlocks = 20;
    public static float NormalizedBlockTextureSize
    {
        get { return 1f / TextureAtlasSizeInBlocks; }
    }

    public static readonly Vector3[] VoxelVerts =
    {
        new Vector3(0.0f, 0.0f, 0.0f),
        new Vector3(1.0f, 0.0f, 0.0f),
        new Vector3(1.0f, 1.0f, 0.0f),
        new Vector3(0.0f, 1.0f, 0.0f),
        new Vector3(0.0f, 0.0f, 1.0f),
        new Vector3(1.0f, 0.0f, 1.0f),
        new Vector3(1.0f, 1.0f, 1.0f),
        new Vector3(0.0f, 1.0f, 1.0f),
    };

    public static readonly Vector3[] FaceChecks =
    {
        new Vector3(0.0f, 0.0f, -1.0f),
        new Vector3(0.0f, 0.0f, 1.0f),
        new Vector3(0.0f, 1.0f, 0.0f),
        new Vector3(0.0f, -1.0f, 0.0f),
        new Vector3(-1.0f, 0.0f, 0.0f),
        new Vector3(1.0f, 0.0f, 0.0f)
    };

    public static readonly int[,] VoxelTris =
    {
        {0, 3, 1, 2}, // Back Face
		{5, 6, 4, 7}, // Front Face
		{3, 7, 2, 6}, // Top Face
		{1, 5, 0, 4}, // Bottom Face
		{4, 7, 0, 3}, // Left Face
		{1, 2, 5, 6} // Right Face
	};

    public static readonly Vector2[] VoxelUvs =
    {
        new Vector2 (0.0f, 0.0f),
        new Vector2 (0.0f, 1.0f),
        new Vector2 (1.0f, 0.0f),
        new Vector2 (1.0f, 1.0f)
    };

    public static readonly Vector3[] HalfVoxelVertsDown = new Vector3[8]
{
    new Vector3(0, 0, 0),
    new Vector3(1, 0, 0),
    new Vector3(1, 0.5f, 0),
    new Vector3(0, 0.5f, 0),
    new Vector3(0, 0, 1),
    new Vector3(1, 0, 1),
    new Vector3(1, 0.5f, 1),
    new Vector3(0, 0.5f, 1)
};

    public static readonly Vector3[] HalfVoxelVertsUp = new Vector3[8]
{
    new Vector3(0, 0.5f, 0),
    new Vector3(1, 0.5f, 0),
    new Vector3(1, 1f,   0),
    new Vector3(0, 1f,   0),
    new Vector3(0, 0.5f, 1),
    new Vector3(1, 0.5f, 1),
    new Vector3(1, 1f,   1),
    new Vector3(0, 1f,   1)
};


    public static readonly Vector3[][] SlabVertsPack =
{
    HalfVoxelVertsDown,
    HalfVoxelVertsUp,
    VoxelVerts,

};

    public static readonly Vector3[][] DefaultVertsPack =
    {
        VoxelVerts

    };


    public static readonly Vector3[] DoorClosedNorth = new Vector3[8] // прижата к X-
{
    new Vector3(0f, 0f, 0f),
    new Vector3(0.1f, 0f, 0f),
    new Vector3(0.1f, 1f, 0f),
    new Vector3(0f, 1f, 0f),
    new Vector3(0f, 0f, 1f),
    new Vector3(0.1f, 0f, 1f),
    new Vector3(0.1f, 1f, 1f),
    new Vector3(0f, 1f, 1f)
};

    public static readonly Vector3[] DoorClosedEast = new Vector3[8] // прижата к Z-
    {
    new Vector3(0f, 0f, 0f),
    new Vector3(1f, 0f, 0f),
    new Vector3(1f, 1f, 0f),
    new Vector3(0f, 1f, 0f),
    new Vector3(0f, 0f, 0.1f),
    new Vector3(1f, 0f, 0.1f),
    new Vector3(1f, 1f, 0.1f),
    new Vector3(0f, 1f, 0.1f)
    };

    public static readonly Vector3[] DoorClosedSouth = new Vector3[8] // прижата к X+
    {
    new Vector3(0.9f, 0f, 0f),
    new Vector3(1f, 0f, 0f),
    new Vector3(1f, 1f, 0f),
    new Vector3(0.9f, 1f, 0f),
    new Vector3(0.9f, 0f, 1f),
    new Vector3(1f, 0f, 1f),
    new Vector3(1f, 1f, 1f),
    new Vector3(0.9f, 1f, 1f)
    };

    public static readonly Vector3[] DoorClosedWest = new Vector3[8] // прижата к Z+
    {
    new Vector3(0f, 0f, 0.9f),
    new Vector3(1f, 0f, 0.9f),
    new Vector3(1f, 1f, 0.9f),
    new Vector3(0f, 1f, 0.9f),
    new Vector3(0f, 0f, 1f),
    new Vector3(1f, 0f, 1f),
    new Vector3(1f, 1f, 1f),
    new Vector3(0f, 1f, 1f)
    };

    public static readonly Vector3[][] DoorVertsClosedPack = new Vector3[][]
    {
    DoorClosedWest  , // 3 — запад

    DoorClosedNorth, // 0 — север
    DoorClosedEast,  // 1 — восток
    DoorClosedSouth, // 2 — юг
    };

    public static readonly Bounds DoorBoundsNorth = new Bounds(
    center: new Vector3(0.05f, 0.5f, 0.5f),
    size: new Vector3(0.1f, 1f, 1f)
);

    public static readonly Bounds DoorBoundsEast = new Bounds(
        center: new Vector3(0.5f, 0.5f, 0.05f),
        size: new Vector3(1f, 1f, 0.1f)
    );

    public static readonly Bounds DoorBoundsSouth = new Bounds(
        center: new Vector3(0.95f, 0.5f, 0.5f),
        size: new Vector3(0.1f, 1f, 1f)
    );

    public static readonly Bounds DoorBoundsWest = new Bounds(
        center: new Vector3(0.5f, 0.5f, 0.95f),
        size: new Vector3(1f, 1f, 0.1f)
    );

    public static readonly Bounds[] DoorBounds = new Bounds[]
    {
        DoorBoundsWest ,
        DoorBoundsNorth,
        DoorBoundsEast,
        DoorBoundsSouth,
    };
}
