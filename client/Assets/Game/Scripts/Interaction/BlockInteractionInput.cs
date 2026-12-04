using System;
using UnityEngine;

public sealed class BlockInteractionInput : MonoBehaviour
{
    private BlockInteractor interactor;
    private BlockBreakController breakController;
    private PlayerInputReader input;
    private FoodUseController food;

    public void Initialize(BlockInteractor targetInteractor, BlockBreakController targetBreakController,
        PlayerInputReader inputReader, FoodUseController foodController)
    {
        if (interactor != null) return;
        interactor = targetInteractor != null ? targetInteractor : throw new ArgumentNullException(nameof(targetInteractor));
        breakController = targetBreakController != null ? targetBreakController : throw new ArgumentNullException(nameof(targetBreakController));
        input = inputReader != null ? inputReader : throw new ArgumentNullException(nameof(inputReader));
        food = foodController != null ? foodController : throw new ArgumentNullException(nameof(foodController));
    }

    private void Update()
    {
        if (interactor == null || breakController == null) return;

        // Secondary touch input uses the targeted block. Timed eating remains
        // a held desktop RMB interaction.
        if (input.SecondaryPressed && (!input.SecondaryHeld || !food.TryBeginEating()))
            interactor.UseTargetedBlock();
        food.TickHeld(input.SecondaryHeld);

        // Both touch schemes provide explicit primary input; other UI pointers stay blocked.
        bool creative = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive;
        bool creativeRepeat = creative && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        bool wantsBreak = creative && !creativeRepeat ? input.PrimaryPressed : input.PrimaryHeld;
        if (wantsBreak && (!input.PointerBlocked || input.MobilePrimaryHeld))
            breakController.BeginTargetedBreak(creative && !creativeRepeat);

        if (input.PrimaryReleased)
            breakController.CancelTargetedBreak();
    }
}
