using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[Serializable]
public sealed class WorldgenBiomeCatalogDocument
{
    public int format;
    public BiomeDefinition[] biomes;
    public BiomeDefinition[] specialBiomes;
}

[Serializable]
public sealed class BiomeDefinition
{
    public string key;
    public string name;
    public int solidGroundHeight;
    public NoiseOctaveDefinition[] noiseOctaves;
    public SurfaceDefinition surface;
    public TreePlacementDefinition trees;
    public LodeDefinition[] lodes;
}

[Serializable] public sealed class SurfaceDefinition { public string topBlock; public string underBlock; public string baseBlock; }
[Serializable] public sealed class LodeDefinition { public string name; public string block; public int minHeight; public int maxHeight; public int attemptsPerChunk; public int veinLength; }
[Serializable] public sealed class TreePlacementDefinition
{
    public float treeZoneScale;
    public float treeZoneThreshold;
    public float treePlacementScale;
    public float treePlacementThreshold;
    public TreeDefinition[] entries;
}
[Serializable] public sealed class TreeDefinition { public string treeType; public string trunkBlock; public string leavesBlock; public int minTrunkHeight; public int maxTrunkHeight; }
[Serializable] public sealed class NoiseOctaveDefinition { public string noiseType; public float frequency; public float amplitude; }

public sealed class RuntimeBiome
{
    public string Key { get; }
    public string Name { get; }
    public int SolidGroundHeight { get; }
    public RuntimeNoiseOctave[] NoiseOctaves { get; }
    public Items TopBlock { get; }
    public Items UnderBlock { get; }
    public Items BaseBlock { get; }
    public float TreeZoneScale { get; }
    public float TreeZoneThreshold { get; }
    public float TreePlacementScale { get; }
    public float TreePlacementThreshold { get; }
    public RuntimeTree[] Trees { get; }
    public RuntimeLode[] Lodes { get; }

    public RuntimeBiome(BiomeDefinition definition, Items topBlock, Items underBlock, Items baseBlock,
        RuntimeNoiseOctave[] noiseOctaves, RuntimeTree[] trees, RuntimeLode[] lodes)
    {
        Key = definition.key; Name = definition.name; SolidGroundHeight = definition.solidGroundHeight;
        TopBlock = topBlock; UnderBlock = underBlock; BaseBlock = baseBlock; NoiseOctaves = noiseOctaves;
        TreeZoneScale = definition.trees.treeZoneScale; TreeZoneThreshold = definition.trees.treeZoneThreshold;
        TreePlacementScale = definition.trees.treePlacementScale; TreePlacementThreshold = definition.trees.treePlacementThreshold;
        Trees = trees; Lodes = lodes;
    }
}

public readonly struct RuntimeNoiseOctave
{
    public readonly FastNoiseLite.NoiseType NoiseType; public readonly float Frequency; public readonly float Amplitude;
    public RuntimeNoiseOctave(FastNoiseLite.NoiseType noiseType, float frequency, float amplitude)
    { NoiseType = noiseType; Frequency = frequency; Amplitude = amplitude; }
}

public readonly struct RuntimeLode
{
    public readonly Items Block; public readonly int MinHeight; public readonly int MaxHeight;
    public readonly int AttemptsPerChunk; public readonly int VeinLength;
    public RuntimeLode(Items block, int minHeight, int maxHeight, int attemptsPerChunk, int veinLength)
    { Block = block; MinHeight = minHeight; MaxHeight = maxHeight; AttemptsPerChunk = attemptsPerChunk; VeinLength = veinLength; }
}

public sealed class RuntimeTree : ITreeDefinition
{
    public TreeType TreeType { get; } public Items TrunkBlock { get; } public Items LeavesBlock { get; }
    public int MinTrunkHeight { get; } public int MaxTrunkHeight { get; }
    public RuntimeTree(TreeType treeType, Items trunkBlock, Items leavesBlock, int minTrunkHeight, int maxTrunkHeight)
    { TreeType = treeType; TrunkBlock = trunkBlock; LeavesBlock = leavesBlock; MinTrunkHeight = minTrunkHeight; MaxTrunkHeight = maxTrunkHeight; }
}

public static class WorldgenBiomeCatalog
{
    private const string ResourcePath = "Content/Worldgen/biomes";
    private static RuntimeBiome[] biomes;
    private static RuntimeBiome[] specialBiomes;

    public static RuntimeBiome[] Biomes { get { EnsureLoaded(); return biomes; } }
    public static RuntimeBiome[] SpecialBiomes { get { EnsureLoaded(); return specialBiomes; } }

    public static void EnsureLoaded()
    {
        if (biomes != null) return;
        TextAsset asset = GameContent.Load<TextAsset>(ResourcePath);
        if (asset == null) throw new InvalidOperationException("Missing worldgen catalog: Resources/" + ResourcePath + ".json");
        WorldgenBiomeCatalogDocument document = JsonUtility.FromJson<WorldgenBiomeCatalogDocument>(asset.text);
        if (document == null || document.format != 1 || document.biomes == null || document.biomes.Length == 0)
            throw new InvalidOperationException("Unsupported or empty worldgen biome catalog");
        var blocksByKey = ContentCatalog.Document.blocks.ToDictionary(block => block.key, StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        biomes = document.biomes.Select(definition => CompileBiome(definition, blocksByKey, keys)).ToArray();
        specialBiomes = (document.specialBiomes ?? Array.Empty<BiomeDefinition>())
            .Select(definition => CompileBiome(definition, blocksByKey, keys)).ToArray();
    }

    private static RuntimeBiome CompileBiome(BiomeDefinition definition, Dictionary<string, BlockContentDefinition> blocksByKey,
        HashSet<string> biomeKeys)
    {
        if (definition == null || string.IsNullOrWhiteSpace(definition.key) || !definition.key.Contains(":") || !biomeKeys.Add(definition.key) ||
            definition.solidGroundHeight < 0 || definition.solidGroundHeight >= VoxelData.ChunkHeight || definition.surface == null || definition.trees == null)
            throw new InvalidOperationException("Invalid worldgen biome: " + (definition?.key ?? "<null>"));
        Items top = ResolveBlock(definition.key, "surface.topBlock", definition.surface.topBlock, blocksByKey);
        Items under = ResolveBlock(definition.key, "surface.underBlock", definition.surface.underBlock, blocksByKey);
        Items baseBlock = ResolveBlock(definition.key, "surface.baseBlock", definition.surface.baseBlock, blocksByKey);
        ValidateTreeSettings(definition);
        RuntimeNoiseOctave[] octaves = (definition.noiseOctaves ?? Array.Empty<NoiseOctaveDefinition>()).Select(octave =>
        {
            if (octave == null || !Enum.TryParse(octave.noiseType, true, out FastNoiseLite.NoiseType type) ||
                octave.frequency <= 0f || float.IsNaN(octave.frequency) || float.IsInfinity(octave.frequency) ||
                float.IsNaN(octave.amplitude) || float.IsInfinity(octave.amplitude))
                throw new InvalidOperationException($"Invalid noise octave in biome {definition.key}");
            return new RuntimeNoiseOctave(type, octave.frequency, octave.amplitude);
        }).ToArray();
        RuntimeTree[] trees = (definition.trees.entries ?? Array.Empty<TreeDefinition>()).Select(tree => CompileTree(definition.key, tree, blocksByKey)).ToArray();
        RuntimeLode[] lodes = (definition.lodes ?? Array.Empty<LodeDefinition>()).Select(lode => CompileLode(definition.key, lode, blocksByKey)).ToArray();
        return new RuntimeBiome(definition, top, under, baseBlock, octaves, trees, lodes);
    }

    private static void ValidateTreeSettings(BiomeDefinition biome)
    {
        TreePlacementDefinition trees = biome.trees;
        if (trees.treeZoneScale <= 0f || trees.treePlacementScale <= 0f || float.IsNaN(trees.treeZoneScale) || float.IsInfinity(trees.treeZoneScale) ||
            float.IsNaN(trees.treePlacementScale) || float.IsInfinity(trees.treePlacementScale) || trees.treeZoneThreshold < 0f || trees.treeZoneThreshold > 1f ||
            trees.treePlacementThreshold < 0f || trees.treePlacementThreshold > 1f)
            throw new InvalidOperationException($"Invalid tree placement settings in biome {biome.key}");
    }

    private static RuntimeTree CompileTree(string biomeKey, TreeDefinition tree, Dictionary<string, BlockContentDefinition> blocksByKey)
    {
        if (tree == null || !Enum.TryParse(tree.treeType, true, out TreeType treeType) || tree.minTrunkHeight < 1 || tree.minTrunkHeight > tree.maxTrunkHeight)
            throw new InvalidOperationException($"Invalid tree definition in biome {biomeKey}");
        Items trunk = ResolveBlock(biomeKey, "trees.trunkBlock", tree.trunkBlock, blocksByKey);
        Items leaves = ResolveBlock(biomeKey, "trees.leavesBlock", tree.leavesBlock, blocksByKey);
        if (treeType == TreeType.Cactus)
        {
            if (tree.trunkBlock != "minecraft:cactus" || tree.leavesBlock != "minecraft:cactus")
                throw new InvalidOperationException($"Biome {biomeKey} cactus tree must use minecraft:cactus");
        }
        else if (!tree.trunkBlock.EndsWith("_log", StringComparison.Ordinal) || !tree.leavesBlock.EndsWith("_leaves", StringComparison.Ordinal))
            throw new InvalidOperationException($"Biome {biomeKey} tree must use *_log and *_leaves blocks");
        return new RuntimeTree(treeType, trunk, leaves, tree.minTrunkHeight, tree.maxTrunkHeight);
    }

    private static RuntimeLode CompileLode(string biomeKey, LodeDefinition lode, Dictionary<string, BlockContentDefinition> blocksByKey)
    {
        if (lode == null || lode.minHeight < 0 || lode.minHeight > lode.maxHeight || lode.maxHeight >= VoxelData.ChunkHeight ||
            lode.attemptsPerChunk < 0 || lode.attemptsPerChunk > 64 || lode.veinLength < 1 || lode.veinLength > 16 ||
            string.IsNullOrWhiteSpace(lode.block) || !lode.block.EndsWith("_ore", StringComparison.Ordinal))
            throw new InvalidOperationException($"Invalid lode in biome {biomeKey}");
        return new RuntimeLode(ResolveBlock(biomeKey, "lodes.block", lode.block, blocksByKey), lode.minHeight, lode.maxHeight,
            lode.attemptsPerChunk, lode.veinLength);
    }

    private static Items ResolveBlock(string biomeKey, string field, string blockKey, Dictionary<string, BlockContentDefinition> blocksByKey)
    {
        if (string.IsNullOrWhiteSpace(blockKey) || !blocksByKey.TryGetValue(blockKey, out BlockContentDefinition block))
            throw new InvalidOperationException($"Biome {biomeKey} has unknown block key for {field}: {blockKey}");
        if (block.id < 0 || block.id > byte.MaxValue)
            throw new InvalidOperationException($"Biome {biomeKey} block {blockKey} for {field} does not fit voxel byte encoding");
        return (Items)block.id;
    }
}
