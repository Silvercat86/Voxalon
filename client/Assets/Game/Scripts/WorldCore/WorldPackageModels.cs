using System;

[Serializable]
public sealed class WorldPackage
{
    public int schemaVersion = 1;
    public string worldId;
    public string worldName;
    public int seed;
    public int generatorVersion = 3;
    public int blockRegistryVersion = 1;
    public WorldPackageSize size;
    public int[] spawn;
    public WorldPackageChunk[] chunks;
}

[Serializable]
public sealed class WorldPackageSize
{
    public int chunksX;
    public int chunksZ;
    public int chunkWidth;
    public int chunkHeight;
}

[Serializable]
public sealed class WorldPackageChunk
{
    public int x;
    public int z;
    public string encoding = "ushort-rle-base64";
    public string checksum;
    public string data;
}
