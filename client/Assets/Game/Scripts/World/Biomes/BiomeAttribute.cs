using System;
using UnityEngine;

[CreateAssetMenu(fileName = "BiomeAttributes", menuName = "Minecraft/Biome Attribute")]
public class BiomeAttribute : ScriptableObject
{
    public string BiomeName;

    public int SolidGroundHeight;
    public int TerrainHeight; 
    public float TerrainScale;

    public NoiseOctaveSettings[] NoiseOctaves;



    [Header("Blocks")]

    public Items TopBlock = Items.Grass;
    public Items UnderBlock = Items.Dirt;
    public Items BaseBlock = Items.Stone;

    [Header("Trees")]
    public float TreeZoneScale = 1.3f;
    [Range(0.1f, 1f)]
    public float TreeZoneThreshold = 0.6f;
    public float TreePlacementScale = 15f;
    [Range(0.1f, 1f)]
    public float TreePlacementThreshold = 0.8f;

    public Tree[] trees;

    public Lode[] Lodes;
}

[System.Serializable]
public class Lode
{
    public string NodeName;
    public Items Block;
    public int MinHeight;
    public int MaxHeight;
    public float Scale;
    public float Threshold;
    public float NoiseOffset;
}

[Serializable]
public class NoiseOctaveSettings
{
    public FastNoiseLite.NoiseType NoiseType = FastNoiseLite.NoiseType.Perlin;
    public float Frequency = 0.005f;
    public float Amplitude = 1f;
    
}
