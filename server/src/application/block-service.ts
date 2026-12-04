import { BlockContentDefinition, ItemContentDefinition, isValidBlockState } from "../content-registry";
import { minimumAcceptedBreakDurationMs } from "../block-action-rules";
import { OAK_DOOR_BLOCK_ID, doorState, pairedDoorPosition, validDoorPair } from "../door-rules";
import { resolveMiningRule } from "../mining-rules";
import { enchantmentLevel } from "../enchantments";
import { BlockChangeData, BlockPositionData, PlayerTransformData } from "../protocol";
import { InventorySlotChange, InventorySlotData, PlayerInventory } from "../player-inventory";

export interface ActiveBreak { position: BlockPositionData; startedAt: number; expectedVoxel: number;
  requiredDurationAtStart: number; }
export interface BlockActionRuntime {
  joined: boolean;
  lastAcceptedTransform?: PlayerTransformData;
  activeBreak?: ActiveBreak;
  lastBreakStartAt: number;
  lastPlaceAt: number;
  placementTokens?: number;
  inventory: PlayerInventory;
}
export interface BlockActionDependencies {
  getVoxel(position: BlockPositionData): number | undefined;
  setVoxel(position: BlockPositionData, voxel: number): void;
  getBlock(id: number): BlockContentDefinition | undefined;
  getItem(id: number): ItemContentDefinition | undefined;
  canModify(transform: PlayerTransformData, position: BlockPositionData): boolean;
  isInReach(position: BlockPositionData): boolean;
  intersectsPlayer(position: BlockPositionData): boolean;
  ensureChest(position: BlockPositionData): void;
  takeChest(position: BlockPositionData): InventorySlotData[] | undefined;
  removeChest(position: BlockPositionData): void;
  ensureFurnace(position: BlockPositionData): void;
  takeFurnace(position: BlockPositionData): InventorySlotData[] | undefined;
  removeFurnace(position: BlockPositionData): void;
  resolveLoot(voxel: number): InventorySlotData[];
  reservePlacement?(position: BlockPositionData, voxel: number, selected: InventorySlotData): boolean;
  cancelReservedPlacement?(position: BlockPositionData, voxel: number, selected: InventorySlotData): void;
}
export type BlockActionResult =
  | { kind: "rejected"; code: "invalid_state" | "out_of_range" | "rate_limited" | "too_fast" | "collision" | "conflict"; message: string }
  | { kind: "started" }
  | { kind: "cancelled" }
  | { kind: "broken"; position: BlockPositionData; voxel: number; drops: InventorySlotData[]; chestBroken: boolean; furnaceBroken: boolean; pairedDoor?: BlockPositionData }
  | { kind: "placed"; position: BlockPositionData; voxel: number; inventoryChange: InventorySlotChange; pairedDoor?: BlockChangeData };
export type PreparedBreak = Extract<BlockActionResult, { kind: "broken" }>;

// A small placement burst absorbs packets released together after a server
// stall. The refill still bounds sustained placement independently of mining.
const placementBurst = 4;
const placementRefillPerMs = 40 / 1000;
const instantBreakThresholdMs = 50; // one Minecraft server tick

function sameBlock(left: BlockPositionData, right: BlockPositionData): boolean {
  return left.x === right.x && left.y === right.y && left.z === right.z;
}
function validRuntime(runtime: BlockActionRuntime): runtime is BlockActionRuntime & { lastAcceptedTransform: PlayerTransformData } {
  return runtime.joined && runtime.lastAcceptedTransform !== undefined;
}

export function startBreaking(runtime: BlockActionRuntime, position: BlockPositionData | null, now: number, dependencies: BlockActionDependencies): BlockActionResult {
  if (!validRuntime(runtime)) return { kind: "rejected", code: "invalid_state", message: "Join is required" };
  runtime.lastBreakStartAt = now;
  const voxel = position === null ? undefined : dependencies.getVoxel(position);
  if (position === null || !dependencies.canModify(runtime.lastAcceptedTransform, position) || !dependencies.isInReach(position) || (voxel ?? 0) <= 1)
    return { kind: "rejected", code: "out_of_range", message: "Rejected start breaking" };
  const block = dependencies.getBlock(voxel! & 0xff);
  if (block === undefined) return { kind: "rejected", code: "invalid_state", message: "Unknown block definition" };
  const selected = runtime.inventory.selected();
  const held = dependencies.getItem(selected.itemId);
  const requiredDurationAtStart = resolveMiningRule(block, {
    ...held, efficiencyLevel: held?.tool === block.effectiveTool
      ? enchantmentLevel(selected.components, "minecraft:efficiency") : 0,
  }).requiredBreakDuration;
  runtime.activeBreak = { position, startedAt: now, expectedVoxel: voxel!, requiredDurationAtStart };
  return { kind: "started" };
}

export function cancelBreaking(runtime: BlockActionRuntime, position: BlockPositionData | null): BlockActionResult {
  if (position !== null && runtime.activeBreak !== undefined && sameBlock(runtime.activeBreak.position, position)) runtime.activeBreak = undefined;
  return { kind: "cancelled" };
}

export function prepareBreaking(runtime: BlockActionRuntime, position: BlockPositionData | null, now: number, dependencies: BlockActionDependencies):
    Exclude<BlockActionResult, { kind: "broken" }> | PreparedBreak {
  const activeBreak = runtime.activeBreak;
  if (!validRuntime(runtime) || position === null || activeBreak === undefined || !sameBlock(activeBreak.position, position) ||
      !dependencies.canModify(runtime.lastAcceptedTransform, position) || !dependencies.isInReach(position) ||
      dependencies.getVoxel(position) !== activeBreak.expectedVoxel) {
    runtime.activeBreak = undefined;
    return { kind: "rejected", code: "invalid_state", message: "Rejected complete breaking" };
  }
  const block = dependencies.getBlock(activeBreak.expectedVoxel & 0xff);
  if (block === undefined) {
    runtime.activeBreak = undefined;
    return { kind: "rejected", code: "invalid_state", message: "Unknown block definition" };
  }
  const selected = runtime.inventory.selected();
  const held = dependencies.getItem(selected.itemId);
  const mining = resolveMiningRule(block, {
    ...held, efficiencyLevel: held?.tool === block.effectiveTool
      ? enchantmentLevel(selected.components, "minecraft:efficiency") : 0,
  });
  // Client and server share the same mining definitions.  Keep a large timing
  // allowance here for frame drops and network jitter; this only rejects blatant
  // instant-mining attempts.
  const requiredDuration = Math.max(activeBreak.requiredDurationAtStart, mining.requiredBreakDuration);
  const requiredMs = Math.round(requiredDuration * 1000);
  const minimumMs = requiredMs <= instantBreakThresholdMs ? 0 : minimumAcceptedBreakDurationMs(requiredMs, .5);
  if (!Number.isFinite(requiredDuration) || now - activeBreak.startedAt < minimumMs)
    return { kind: "rejected", code: "too_fast", message: "Block was broken too quickly" };
  const state = doorState(activeBreak.expectedVoxel);
  const pairedDoor = state === undefined ? undefined : pairedDoorPosition(position, state);
  const hasPairedDoor = pairedDoor !== undefined && validDoorPair(activeBreak.expectedVoxel,
    dependencies.getVoxel(pairedDoor) ?? 0);
  if (hasPairedDoor && !dependencies.canModify(runtime.lastAcceptedTransform, pairedDoor!))
    return { kind: "rejected", code: "out_of_range", message: "Door pair is protected" };
  const chestBroken = activeBreak.expectedVoxel % 256 === 17;
  const furnaceBroken = activeBreak.expectedVoxel % 256 === 15;
  const chestDrops = chestBroken ? dependencies.takeChest(position) ?? [] : [];
  const furnaceDrops = furnaceBroken ? dependencies.takeFurnace(position) ?? [] : [];
  return { kind: "broken", position, voxel: activeBreak.expectedVoxel, chestBroken, furnaceBroken,
    pairedDoor: hasPairedDoor ? pairedDoor : undefined,
    drops: chestDrops.concat(furnaceDrops, mining.canHarvestLoot ? dependencies.resolveLoot(activeBreak.expectedVoxel) : []) };
}

/** Applies an already validated break. Keeping it separate makes a durable
 * furnace break able to journal its exact drops before the world is mutated. */
export function applyPreparedBreak(runtime: BlockActionRuntime, prepared: PreparedBreak, dependencies: BlockActionDependencies): void {
  runtime.activeBreak = undefined;
  dependencies.setVoxel(prepared.position, 0);
  if (prepared.pairedDoor !== undefined) dependencies.setVoxel(prepared.pairedDoor, 0);
  if (prepared.chestBroken) dependencies.removeChest(prepared.position);
  if (prepared.furnaceBroken) dependencies.removeFurnace(prepared.position);
}

export function completeBreaking(runtime: BlockActionRuntime, position: BlockPositionData | null, now: number, dependencies: BlockActionDependencies): BlockActionResult {
  const prepared = prepareBreaking(runtime, position, now, dependencies);
  if (prepared.kind !== "broken") return prepared;
  applyPreparedBreak(runtime, prepared, dependencies);
  return prepared;
}

export function placeBlock(runtime: BlockActionRuntime, change: BlockChangeData | null, now: number, dependencies: BlockActionDependencies): BlockActionResult {
  if (!validRuntime(runtime)) return { kind: "rejected", code: "invalid_state", message: "Join is required" };
  const tokens = Math.min(placementBurst, (runtime.placementTokens ?? placementBurst) +
    Math.max(0, now - runtime.lastPlaceAt) * placementRefillPerMs);
  runtime.lastPlaceAt = now;
  runtime.placementTokens = tokens < 1 ? tokens : tokens - 1;
  if (tokens < 1)
    return { kind: "rejected", code: "rate_limited", message: "Block action rate limit exceeded" };
  const requestedItemId = change === null ? 0 : change.voxel & 0xff;
  const requestedState = change === null ? 0 : (change.voxel >>> 8) & 0xff;
  const requestedBlock = dependencies.getBlock(requestedItemId);
  const selected = runtime.inventory.selected();
  if (change === null || change.voxel === 0 || requestedItemId <= 1 || requestedItemId === 50 || requestedBlock === undefined ||
      !isValidBlockState(requestedBlock, requestedState) || selected.itemId !== requestedItemId || selected.count <= 0 ||
      change.position.y <= 0 || change.position.y > 126 || !dependencies.canModify(runtime.lastAcceptedTransform, change.position) ||
      !dependencies.isInReach(change.position) || (dependencies.getVoxel(change.position) ?? 0) !== 0)
    return { kind: "rejected", code: "invalid_state", message: "Rejected block placement" };
  if (dependencies.intersectsPlayer(change.position))
    return { kind: "rejected", code: "collision", message: "Block intersects a player" };
  const pairedDoorPositionValue = requestedItemId === OAK_DOOR_BLOCK_ID
    ? { x: change.position.x, y: change.position.y + 1, z: change.position.z } : undefined;
  if (pairedDoorPositionValue !== undefined && (pairedDoorPositionValue.y >= 128 ||
      (dependencies.getVoxel(pairedDoorPositionValue) ?? 0) !== 0 ||
      !dependencies.canModify(runtime.lastAcceptedTransform, pairedDoorPositionValue) ||
      dependencies.intersectsPlayer(pairedDoorPositionValue)))
    return { kind: "rejected", code: "invalid_state", message: "Door upper half cannot be placed" };
  if (dependencies.reservePlacement?.(change.position, change.voxel, selected) === false)
    return { kind: "rejected", code: "invalid_state", message: "Rejected protected block placement" };
  const inventoryChange = runtime.inventory.consumeSelected(selected.itemId);
  if (inventoryChange === null) {
    dependencies.cancelReservedPlacement?.(change.position, change.voxel, selected);
    return { kind: "rejected", code: "conflict", message: "Inventory changed" };
  }
  runtime.activeBreak = undefined;
  dependencies.setVoxel(change.position, change.voxel);
  const pairedDoor = pairedDoorPositionValue === undefined ? undefined : {
    position: pairedDoorPositionValue, voxel: OAK_DOOR_BLOCK_ID | ((requestedState + 4) << 8),
  };
  if (pairedDoor !== undefined) dependencies.setVoxel(pairedDoor.position, pairedDoor.voxel);
  if (requestedItemId === 17) dependencies.ensureChest(change.position);
  if (requestedItemId === 15) dependencies.ensureFurnace(change.position);
  return { kind: "placed", position: change.position, voxel: change.voxel, inventoryChange, pairedDoor };
}
