using UnityEngine;

public sealed class PlayerActionInput : MonoBehaviour
{
    private World world;
    private Inventory inventory;
    private PlayerHealthController health;
    private PlayerInputReader input;
    private CombatController combat;
    private Player owner;
    public bool PickupCooldown { get; private set; }

    public void Initialize(World targetWorld, Inventory targetInventory, PlayerHealthController targetHealth, PlayerInputReader inputReader)
    { world = targetWorld; inventory = targetInventory; health = targetHealth; input = inputReader;
      combat = GetComponent<CombatController>(); owner = GetComponent<Player>(); }

    private void Update()
    {
        if (world == null || health.IsDead) return;
        if (input.DropPressed) DropSelected();
        bool gestureMining = input.TouchControlsActive &&
            MobileControlSchemeSettings.Current == MobileControlScheme.Gestures && input.MobilePrimaryHeld;
        if (input.PrimaryPressed && (!input.PointerBlocked || input.MobilePrimaryHeld) && !gestureMining) Attack();
    }

    private void DropSelected()
    {
        Camera camera = Camera.main; InventoryItem slot = inventory.GetSelectedInventoryBlock();
        if (camera == null || slot == null || slot.Count <= 0) return;
        PickupCooldown = true; Invoke(nameof(ClearPickupCooldown), .5f);
        inventory.DropSelectedItem(camera.transform.position, camera.transform.forward, input.DropAllHeld);
    }

    private void Attack()
    {
        if (combat == null || !combat.TryAttackTargetFrom(Camera.main, out SessionActionResult result)) return;
        owner?.TriggerSwing();
        owner?.PlayAttackSound(result.IsAccepted);
    }

    public void HandleMobileTap()
    {
        if (world == null || health.IsDead || !input.GameplayEnabled) return;
        if (combat != null && combat.TryAttackTargetFrom(Camera.main, out SessionActionResult result))
        {
            owner?.TriggerSwing();
            owner?.PlayAttackSound(result.IsAccepted);
        }
        else input.TriggerMobileSecondary();
    }

    public void ClearPickupCooldown() => PickupCooldown = false;
}
