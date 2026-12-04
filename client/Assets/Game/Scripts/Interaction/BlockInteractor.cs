using System;
using UnityEngine;

public sealed class BlockInteractor : MonoBehaviour
{
    private World world;
    private IItemSelection itemSelection;
    private IWorldActions worldActions;
    private IContainerSessionActions containerActions;
    private IBlockInteractionContext actor;
    private IBlockBreakStatus breakStatus;
    private BlockTargetingController targeting;
    private RemotePlayerManager remotePlayers;

    public void ConfigureRemotePlayers(RemotePlayerManager players) => remotePlayers = players;

    public void Initialize(World targetWorld, IItemSelection selection, IWorldActions actions, IBlockInteractionContext targetActor,
        IBlockBreakStatus targetBreakStatus, BlockTargetingController targetController)
    {
        world = targetWorld != null ? targetWorld : throw new ArgumentNullException(nameof(targetWorld));
        itemSelection = selection ?? throw new ArgumentNullException(nameof(selection));
        worldActions = actions ?? throw new ArgumentNullException(nameof(actions));
        containerActions = actions as IContainerSessionActions;
        actor = targetActor ?? throw new ArgumentNullException(nameof(targetActor));
        breakStatus = targetBreakStatus ?? throw new ArgumentNullException(nameof(targetBreakStatus));
        targeting = targetController != null ? targetController : throw new ArgumentNullException(nameof(targetController));
    }

    public void UseTargetedBlock()
    {
        if (world == null || targeting == null || !targeting.HasTarget) return;
        Items selectedBlock = itemSelection.SelectedItem;
        VoxelRaycastHit hit = targeting.TargetHit;
        Vector3Int target = hit.Position;
        ushort currentVoxel = world.GetVoxel(target);
        if (currentVoxel != hit.Voxel) return;
        byte targetBlock = VoxelUtils.GetBlockID(currentVoxel);
        if (targetBlock == 0) return;
        bool targetIsPlant = BlockRegistry.Types.TryGetValue((Items)targetBlock, out BlockType targetType) &&
                             targetType.Category == BlockCategory.Plant;
        Vector3Int placement = BlockTargetingRules.ResolvePlacement(target, hit.Point, hit.Normal, targetIsPlant);

        if (targetType?.Interaction == "container")
        {
            if (!breakStatus.IsBreaking &&
                containerActions?.OpenBlockContainer(target.ToBlockPosition()).IsAccepted == true)
                actor.PlayChestSound();
            return;
        }
        if (targetType?.Interaction == "door")
        {
            if (!breakStatus.IsBreaking &&
                (worldActions as IDoorActions)?.UseDoor(target.ToBlockPosition()).IsAccepted == true)
                actor.PlayDoorSound((VoxelUtils.GetBlockState(currentVoxel) & 8) == 0);
            return;
        }
        if (targetType?.interact != null)
        {
            if (!breakStatus.IsBreaking) targetType.interact(target);
            return;
        }
        if (placement.y > 126 || !world.IsVoxelInWorld(placement) || world.CheckForVoxel(placement)) return;
        if (IntersectsPlayer(placement)) return;
        if (selectedBlock == Items.Dynamite)
        {
            SessionActionResult dynamiteResult = (worldActions as IDynamiteActions)?.UseDynamite(placement.ToBlockPosition())
                ?? SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
            if (dynamiteResult.IsAccepted) actor.PlayBlockSound(selectedBlock);
            return;
        }
        if (!BlockRegistry.Types.TryGetValue(selectedBlock, out BlockType selectedType) || selectedType.place == null) return;
        if (selectedType.Category == BlockCategory.Door &&
            IntersectsPlayer(placement + Vector3Int.up)) return;

        byte state = BlockPlacementState.Resolve(selectedType, actor.Position, placement, hit.Normal);
        ushort voxel = VoxelUtils.ComposeVoxel((byte)selectedBlock, state);
        SessionActionResult result = worldActions.PlaceBlock(new PlaceBlockCommand(placement.ToBlockPosition(), voxel));
        if (result.IsAccepted) actor.PlayBlockSound(selectedBlock);
    }

    private bool IntersectsPlayer(Vector3Int cell)
    {
        BlockPosition position = cell.ToBlockPosition();
        Vector3 local = actor.Position;
        return BlockInteractionRules.BlockIntersectsPlayer(position, local.x, local.y, local.z) ||
            remotePlayers != null && remotePlayers.IntersectsBlock(position);
    }
}
