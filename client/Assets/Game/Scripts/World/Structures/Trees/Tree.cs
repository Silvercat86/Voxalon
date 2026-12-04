using System.Collections;
using System.Collections.Generic;
using UnityEngine;


[CreateAssetMenu(fileName = "Tree", menuName = "ScriptableObjects/Tree", order = 1)]
public class Tree : ScriptableObject
    , ITreeDefinition
{
    public TreeType treeType;

    public Items trunkBlock;
    public Items leavesBlock;

    public int minTrunkHeight;
    public int maxTrunkHeight;

    public TreeType TreeType => treeType;
    public Items TrunkBlock => trunkBlock;
    public Items LeavesBlock => leavesBlock;
    public int MinTrunkHeight => minTrunkHeight;
    public int MaxTrunkHeight => maxTrunkHeight;

}

public interface ITreeDefinition
{
    TreeType TreeType { get; }
    Items TrunkBlock { get; }
    Items LeavesBlock { get; }
    int MinTrunkHeight { get; }
    int MaxTrunkHeight { get; }
}
