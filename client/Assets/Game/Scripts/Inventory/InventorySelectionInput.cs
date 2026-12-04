using UnityEngine;

public sealed class InventorySelectionInput : MonoBehaviour
{
    private Inventory inventory;
    public void Initialize(Inventory source) => inventory = source;

    private void Update()
    {
        if (inventory == null) return;
        PlayerInputReader input = Player.Instance?.InputReader;
        bool gameplayEnabled = input?.GameplayEnabled == true;
        float scroll = gameplayEnabled ? Input.GetAxisRaw("Mouse ScrollWheel") : 0f;
        bool creative = gameplayEnabled && DebugMenu.Instance != null &&
                        DebugMenu.Instance.IsCreativeInventoryEnabled();
        if (creative && Input.GetMouseButtonDown(2) && !input.PointerBlocked)
        {
            BlockTargetingController targeting = Player.Instance.GetComponent<BlockTargetingController>();
            if (targeting != null && targeting.HasTarget)
                inventory.PickCreativeBlock((Items)VoxelUtils.GetBlockID(targeting.TargetHit.Voxel));
        }
        if (creative && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
            !Mathf.Approximately(scroll, 0f))
        { inventory.FillNextCreativeHotbarPage(scroll > 0f ? 1 : -1); return; }
        if (scroll > 0f) inventory.SelectSlot(inventory.GetSelectedIndex() - 1);
        else if (scroll < 0f) inventory.SelectSlot(inventory.GetSelectedIndex() + 1);
        for (int slot = 0; slot < PlayerInventoryLayout.HotbarSlotCount; slot++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + slot)) inventory.SelectSlot(slot);
    }
}
