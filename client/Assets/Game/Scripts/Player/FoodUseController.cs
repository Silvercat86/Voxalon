using System;
using UnityEngine;

/// <summary>Turns a held secondary input into a timed food-use intent.</summary>
public sealed class FoodUseController : MonoBehaviour
{
    public const float EatingDurationSeconds = 1.6f;
    private IFoodActions food;
    private IInventorySession inventory;
    private PlayerPresentation presentation;
    private bool eating;
    private ushort itemId;
    private float startedAt;

    public bool IsEating => eating;

    public void Initialize(IFoodActions actions, IInventorySession sourceInventory, PlayerPresentation targetPresentation)
    {
        food = actions ?? throw new ArgumentNullException(nameof(actions));
        inventory = sourceInventory ?? throw new ArgumentNullException(nameof(sourceInventory));
        presentation = targetPresentation ?? throw new ArgumentNullException(nameof(targetPresentation));
        food.SaturationChanged += OnSaturationChanged;
        inventory.SelectedSlotChanged += OnSelectedSlotChanged;
        OnSaturationChanged(new SaturationChangedEvent(food.Saturation, food.MaximumSaturation));
    }

    public bool TryBeginEating()
    {
        if (eating || food == null || inventory == null || food.Saturation >= food.MaximumSaturation) return eating;
        InventorySlotState selected = inventory.GetSlot(inventory.SelectedSlot);
        if (!IsFood(selected.ItemId) || selected.Count == 0) return false;
        SessionActionResult result = food.StartEating(new StartEatingCommand(selected.ItemId));
        if (!result.IsAccepted) return false;
        eating = true;
        itemId = selected.ItemId;
        startedAt = Time.unscaledTime;
        return true;
    }

    public void TickHeld(bool held)
    {
        if (!eating) return;
        InventorySlotState selected = inventory.GetSlot(inventory.SelectedSlot);
        if (!held || selected.ItemId != itemId || selected.Count == 0)
        {
            CancelEating();
            return;
        }
        if (Time.unscaledTime - startedAt < EatingDurationSeconds) return;
        food.CompleteEating(new StartEatingCommand(itemId));
        eating = false;
        itemId = 0;
    }

    public void CancelEating()
    {
        if (!eating) return;
        eating = false;
        itemId = 0;
        food?.CancelEating();
    }

    private static bool IsFood(ushort candidate)
    {
        foreach (ItemContentDefinition item in ContentCatalog.Document.items)
            if (item.id == candidate) return item.food > 0;
        return false;
    }

    private void OnSelectedSlotChanged(int _) => CancelEating();
    private void OnSaturationChanged(SaturationChangedEvent value) => presentation?.ShowSaturation(value.Current, value.Maximum);

    private void OnDestroy()
    {
        if (food != null) food.SaturationChanged -= OnSaturationChanged;
        if (inventory != null) inventory.SelectedSlotChanged -= OnSelectedSlotChanged;
    }
}
