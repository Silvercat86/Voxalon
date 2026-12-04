import { InventorySlotChange, InventorySlotData, PlayerInventory } from "./player-inventory";
import { PlayerLifeState } from "./player-state-store";
import { deathDropPolicy, DeathDropPolicy } from "./death-drop-policy";

export interface DeathPlayerState {
  inventory: PlayerInventory;
  equipment: InventorySlotData[];
  equipmentRevision: number;
  health: number;
  lifeState: PlayerLifeState;
  respawnAt?: number;
  activeBreak?: unknown;
  openContainers: Map<number, unknown>;
}

export interface DeathDrop { itemId: number; count: number; components?: InventorySlotData["components"]; }
export interface DeathResult { inventoryChanges: InventorySlotChange[]; drops: DeathDrop[]; }

export function applyDeath(
  state: DeathPlayerState,
  now: number,
  respawnDelayMs: number,
  policy: DeathDropPolicy = deathDropPolicy,
  random: () => number = Math.random,
): DeathResult | undefined {
  if (state.lifeState !== "alive") return undefined;
  state.lifeState = "dead";
  state.health = 0;
  state.respawnAt = now + Math.max(0, respawnDelayMs);
  state.activeBreak = undefined;
  state.openContainers.clear();
  const inventoryChanges: InventorySlotChange[] = [];
  const drops: DeathDrop[] = [];
  const inventory = state.inventory.snapshot();
  // Event trophies are guaranteed to drop even from an otherwise protected slot.
  for (let slot = 0; slot < inventory.slots.length; slot++) {
    const item = inventory.slots[slot];
    if (!policy.guaranteedDropItem?.(item) || item.count === 0) continue;
    const removed = state.inventory.swapExternal(slot, { itemId: 0, count: 0 });
    if (removed !== null) { drops.push({ ...item }); inventoryChanges.push(removed.inventory); }
  }
  for (let slot = 3; slot < inventory.slots.length; slot++) {
    const item = inventory.slots[slot];
    if (item.itemId === 0 || item.count === 0 || policy.guaranteedDropItem?.(item) ||
        policy.protectedItemIds?.has(item.itemId) || random() >= policy.inventorySlotDropChance) continue;
    const removed = state.inventory.swapExternal(slot, { itemId: 0, count: 0 });
    if (removed === null) continue;
    drops.push({ ...item });
    inventoryChanges.push(removed.inventory);
  }
  for (let index = 0; index < state.equipment.length; index++) {
    const item = state.equipment[index];
    if (item.itemId === 0 || item.count === 0 || random() >= policy.armorPieceDropChance) continue;
    drops.push({ ...item });
    state.equipment[index] = { itemId: 0, count: 0 };
    state.equipmentRevision = (state.equipmentRevision + 1) >>> 0;
  }
  return { inventoryChanges, drops };
}
