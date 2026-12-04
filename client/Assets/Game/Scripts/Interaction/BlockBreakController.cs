using System;
using UnityEngine;

public sealed class BlockBreakController : MonoBehaviour, IBlockBreakStatus
{
    private const int StageCount = 10;
    // A rejected online start must not turn a held primary button into a packet
    // flood. The input loop will make one fresh attempt after this short pause.
    private const float RejectedStartRetryCooldownSeconds = 0.25f;
    private const float MinimumStartCadenceSeconds = 0.05f;
    private const float BlockHitIntervalSeconds = 0.25f;
    private const float FirstBlockHitDelaySeconds = 0.12f;
    private readonly BlockBreakState state = new BlockBreakState();
    private World world;
    private IItemSelection itemSelection;
    private IWorldActions worldActions;
    private BlockTargetingController targeting;
    private BlockHighlighter highlighter;
    private IBlockInteractionContext presentation;
    private IPresentationSource presentationSource;
    private bool awaitingCompletedBlockChange;
    private bool awaitingStartAuthorization;
    private BlockPosition awaitingCompletedPosition;
    private float awaitingCompletedUntil;
    private float nextStartAttemptAt;
    private float nextBlockHitAt;
    private bool activeCreativeBreak;

    public bool IsBreaking => state.IsActive;

    public void Initialize(World targetWorld, IItemSelection selection, IWorldActions actions,
        BlockTargetingController targetController, IBlockInteractionContext playerPresentation)
    {
        if (itemSelection != null) itemSelection.MiningItemChanged -= OnMiningItemChanged;
        if (worldActions != null) worldActions.BlockChanged -= OnBlockChanged;
        if (presentationSource != null) presentationSource.ActionRejected -= OnActionRejected;
        world = targetWorld != null ? targetWorld : throw new ArgumentNullException(nameof(targetWorld));
        itemSelection = selection ?? throw new ArgumentNullException(nameof(selection));
        itemSelection.MiningItemChanged += OnMiningItemChanged;
        worldActions = actions ?? throw new ArgumentNullException(nameof(actions));
        worldActions.BlockChanged += OnBlockChanged;
        presentationSource = actions as IPresentationSource;
        if (presentationSource != null) presentationSource.ActionRejected += OnActionRejected;
        targeting = targetController != null ? targetController : throw new ArgumentNullException(nameof(targetController));
        highlighter = targeting.Highlighter;
        presentation = playerPresentation != null ? playerPresentation : throw new ArgumentNullException(nameof(playerPresentation));
    }

    public void BeginTargetedBreak(bool singleCreativeClick = false)
    {
        if (state.IsActive || world == null || !targeting.HasTarget) return;
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        if (Time.unscaledTime < nextStartAttemptAt && !(creative && singleCreativeClick)) return;
        Vector3Int position = targeting.TargetPosition;
        ushort voxel = world.GetVoxel(position);
        byte id = VoxelUtils.GetBlockID(voxel);
        if ((!creative && position.y <= 0) || id == 0 || (!creative && id == (byte)Items.Bedrock)) return;
        if (!BlockRegistry.Types.TryGetValue((Items)id, out BlockType block) || (!creative && block.BreakTime <= 0f)) return;
        if (creative && DebugMenu.Instance.IsCreativeAreaBreakActive)
        {
            if (worldActions is OfflineGameSession offline &&
                offline.BreakCreativeArea(position.ToBlockPosition()) > 0)
            {
                nextStartAttemptAt = Time.unscaledTime + MinimumStartCadenceSeconds;
                presentation.PlayBlockBreakSound((Items)id);
            }
            return;
        }
        if (awaitingCompletedBlockChange)
        {
            if (Time.unscaledTime < awaitingCompletedUntil &&
                awaitingCompletedPosition.Equals(position.ToBlockPosition())) return;
            awaitingCompletedBlockChange = false;
        }
        SessionActionResult startResult = worldActions.StartBreaking(new StartBreakingCommand(position.ToBlockPosition()));
        if (!startResult.IsAccepted)
        {
            nextStartAttemptAt = Time.unscaledTime + RejectedStartRetryCooldownSeconds;
            return;
        }

        awaitingStartAuthorization = startResult.Status == SessionActionStatus.Pending;
        nextStartAttemptAt = Time.unscaledTime + MinimumStartCadenceSeconds;
        nextBlockHitAt = Time.time + FirstBlockHitDelaySeconds;
        activeCreativeBreak = creative;
        state.Begin(position.ToBlockPosition(), voxel, creative ? 0.001f : (worldActions is OfflineGameSession local ? local.MiningService : DefaultMining).Resolve(block,
            itemSelection.SelectedItem, itemSelection.SelectedComponents).RequiredBreakDuration);
        targeting.SetBreakingTarget(true);
        highlighter.SetBreakStage(0);
        if (creative) AdvanceActiveBreak();
    }

    public void CancelTargetedBreak()
    {
        if (!state.IsActive)
        {
            awaitingStartAuthorization = false;
            return;
        }
        state.Cancel();
        awaitingStartAuthorization = false;
        targeting.SetBreakingTarget(false);
        worldActions.CancelBreaking();
        highlighter.SetBreakStage(-1);
    }

    private void OnMiningItemChanged(Items item)
    {
        if (state.IsActive) CancelTargetedBreak();
    }

    private void Update() => AdvanceActiveBreak();

    private void AdvanceActiveBreak()
    {
        if (!state.IsActive) return;
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        if (creative != activeCreativeBreak) { CancelTargetedBreak(); return; }
        Items heldItem = itemSelection.SelectedItem;
        Items blockId = (Items)VoxelUtils.GetBlockID(state.Voxel);
        ItemRegistry.Types.TryGetValue(heldItem, out ItemType item);
        BlockRegistry.Types.TryGetValue(blockId, out BlockType block);
        BlockPosition current = targeting.TargetPosition.ToBlockPosition();
        BlockBreakTickStatus tick = state.Advance(
            Time.deltaTime, current,
            targeting.HasTarget && world.CheckForVoxel(state.Position.ToVector3Int()), StageCount, creative);
        if (tick == BlockBreakTickStatus.StageChanged) highlighter.SetBreakStage(state.Stage);
        else if (tick == BlockBreakTickStatus.Completed)
        {
            awaitingStartAuthorization = false;
            awaitingCompletedBlockChange = true;
            awaitingCompletedPosition = state.Position;
            awaitingCompletedUntil = Time.unscaledTime + 1f;
            SessionActionResult result = worldActions.CompleteBreaking(new CompleteBreakingCommand(state.Position, heldItem));
            if (!result.IsAccepted) awaitingCompletedBlockChange = false;
            if (result.IsAccepted)
                presentation.PlayBlockBreakSound(blockId);
            worldActions.CancelBreaking();
            targeting.SetBreakingTarget(false);
            highlighter.SetBreakStage(-1);
        }
        else if (tick == BlockBreakTickStatus.TargetLost)
        {
            awaitingStartAuthorization = false;
            worldActions.CancelBreaking();
            targeting.SetBreakingTarget(false);
            highlighter.SetBreakStage(-1);
        }
        if (!creative && state.IsActive && Time.time >= nextBlockHitAt)
        {
            nextBlockHitAt = Time.time + BlockHitIntervalSeconds;
            presentation.PlayBlockHitSound(blockId);
        }
    }

    private static readonly ILocalMiningService DefaultMining = new VoxalonLocalMiningService();

    private void OnBlockChanged(BlockChangedEvent change)
    {
        if (!awaitingCompletedBlockChange || !awaitingCompletedPosition.Equals(change.Position)) return;
        awaitingCompletedBlockChange = false;
    }

    private void OnActionRejected(SessionActionRejectedEvent rejection)
    {
        if (awaitingCompletedBlockChange && rejection.Operation == ((byte)BinaryOpcode.CompleteBreaking).ToString() &&
            rejection.Position.HasValue && awaitingCompletedPosition.Equals(rejection.Position.Value))
        {
            awaitingCompletedBlockChange = false;
            nextStartAttemptAt = Time.unscaledTime + RejectedStartRetryCooldownSeconds;
            return;
        }
        if (!state.IsActive || !awaitingStartAuthorization ||
            rejection.Operation != ((byte)BinaryOpcode.StartBreaking).ToString()) return;

        // The server did not start this mining action. Stop its local progress
        // and let the held-button input retry only after a bounded cooldown.
        state.Cancel();
        awaitingStartAuthorization = false;
        nextStartAttemptAt = Time.unscaledTime + RejectedStartRetryCooldownSeconds;
        worldActions.CancelBreaking();
        targeting.SetBreakingTarget(false);
        highlighter.SetBreakStage(-1);
    }

    private void OnDestroy()
    {
        if (itemSelection != null) itemSelection.MiningItemChanged -= OnMiningItemChanged;
        if (worldActions != null) worldActions.BlockChanged -= OnBlockChanged;
        if (presentationSource != null) presentationSource.ActionRejected -= OnActionRejected;
    }
}
