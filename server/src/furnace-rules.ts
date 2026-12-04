import { fuelsByItem, furnaceRecipesByInput, maximumStackForItem } from "./content-registry";
import type { InventorySlotData } from "./player-inventory";

export const FURNACE_INPUT_SLOT = 0;
export const FURNACE_FUEL_SLOT = 1;
export const FURNACE_OUTPUT_SLOT = 2;

export function isEmptyFurnaceSlot(slot: InventorySlotData): boolean {
  return slot.itemId === 0 || slot.count <= 0;
}

/** Server-authoritative rule for every path that puts an item into a furnace. */
export function canInsertIntoFurnaceSlot(slotIndex: number, itemId: number): boolean {
  if (!Number.isInteger(itemId) || itemId <= 0) return false;
  return slotIndex === FURNACE_INPUT_SLOT ? furnaceRecipesByInput.has(itemId) :
    slotIndex === FURNACE_FUEL_SLOT ? fuelsByItem.has(itemId) : false;
}

export function canExtractFromFurnaceSlot(slotIndex: number): boolean {
  return Number.isInteger(slotIndex) && slotIndex >= FURNACE_INPUT_SLOT && slotIndex <= FURNACE_OUTPUT_SLOT;
}

/** Defensive invariant for persisted and post-mutation furnace slots. */
export function isValidFurnaceSlot(slotIndex: number, slot: InventorySlotData): boolean {
  // Persisted empties must be canonical too. Accepting an item id with a zero
  // count would let a corrupt snapshot retain a ghost item between saves.
  if (isEmptyFurnaceSlot(slot)) return slot.itemId === 0 && slot.count === 0 && slot.components === undefined;
  if (!Number.isInteger(slot.count) || slot.count <= 0 || slot.count > maximumStackForItem(slot.itemId)) return false;
  return slotIndex === FURNACE_OUTPUT_SLOT || canInsertIntoFurnaceSlot(slotIndex, slot.itemId);
}
