using UnityEngine;

public interface IBlockInteractionContext
{
    Vector3 Position { get; }
    float Reach { get; }
    void PlayBlockSound(Items block);
    void PlayBlockBreakSound(Items block);
    void PlayBlockHitSound(Items block);
    void PlayChestSound();
    void PlayDoorSound(bool opening);
    bool ConsumeSelectedItem(Items expectedItem, int count = 1);
}
