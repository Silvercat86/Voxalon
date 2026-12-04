import { FurnaceBlockEntity } from "./block-entity-store";
import { fuelsByItem, furnaceRecipesByInput, maximumStackForItem, type FurnaceRecipeDefinition } from "./content-registry";

function empty(item: { itemId: number; count: number }): boolean { return item.itemId === 0 || item.count <= 0; }
function canAcceptOutput(furnace: FurnaceBlockEntity, recipe: FurnaceRecipeDefinition): boolean {
  const output = furnace.slots[2], maximum = maximumStackForItem(recipe.resultItemId);
  return maximum > 0 && (empty(output) || output.itemId === recipe.resultItemId && output.count + recipe.resultCount <= maximum);
}
function recipeFor(furnace: FurnaceBlockEntity): FurnaceRecipeDefinition | undefined {
  const input = furnace.slots[0];
  return empty(input) ? undefined : furnaceRecipesByInput.get(input.itemId);
}

export function canSmelt(furnace: FurnaceBlockEntity): boolean {
  const recipe = recipeFor(furnace); return recipe !== undefined && canAcceptOutput(furnace, recipe);
}

/** Advances one entity only. It deliberately does not perform a world-wide block tick. */
export interface FurnaceAdvanceResult { changed: boolean; slotsChanged: boolean; completedSmelts: number; }
export function advanceFurnaceDetailed(furnace: FurnaceBlockEntity, nowMs: number): FurnaceAdvanceResult {
  const state = furnace.state;
  let elapsed = Math.max(0, Math.min(4 * 60 * 60 * 1000, nowMs - state.lastUpdatedAtMs));
  state.lastUpdatedAtMs = nowMs;
  let changed = false;
  let slotsChanged = false;
  let completions = 0;
  let firstPass = true;
  const resetCooking = () => {
    if (state.cookProgressMs !== 0 || state.cookTotalMs !== 0 || state.activeRecipeKey !== "") {
      state.cookProgressMs = 0; state.cookTotalMs = 0; state.activeRecipeKey = ""; changed = true;
    }
  };
  while ((elapsed > 0 || firstPass) && completions < 4096) {
    firstPass = false;
    const recipe = recipeFor(furnace);
    if (recipe === undefined || !canAcceptOutput(furnace, recipe)) {
      resetCooking();
      if (state.burnRemainingMs <= 0) break;
      const burned = Math.min(elapsed, state.burnRemainingMs);
      state.burnRemainingMs -= burned; elapsed -= burned; changed = true;
      continue;
    }

    if (state.activeRecipeKey !== "" && state.activeRecipeKey !== recipe.key) resetCooking();
    state.cookTotalMs = recipe.cookTimeMs; state.activeRecipeKey = recipe.key;
    if (state.burnRemainingMs <= 0) {
      const fuel = furnace.slots[1], definition = empty(fuel) ? undefined : fuelsByItem.get(fuel.itemId);
      if (definition === undefined) { resetCooking(); break; }
      // Fuel consumption is a single mutation and happens only after output
      // capacity has been checked above.
      fuel.count--;
      if (fuel.count <= 0) { fuel.itemId = 0; fuel.count = 0; delete fuel.components; }
      state.burnRemainingMs = state.burnTotalMs = definition.burnTimeMs;
      changed = true; slotsChanged = true;
    }

    const remainingCook = Math.max(0, recipe.cookTimeMs - state.cookProgressMs);
    const step = Math.min(elapsed, state.burnRemainingMs, remainingCook);
    if (step > 0) {
      state.burnRemainingMs -= step; state.cookProgressMs += step; elapsed -= step; changed = true;
    }
    if (state.cookProgressMs < recipe.cookTimeMs) {
      if (step === 0) break;
      continue;
    }
    // Revalidate complete capacity before atomically consuming input and adding
    // the entire result. There is no partial-output path.
    if (!canAcceptOutput(furnace, recipe)) { resetCooking(); continue; }
    const input = furnace.slots[0], output = furnace.slots[2];
    input.count--;
    if (input.count <= 0) { input.itemId = 0; input.count = 0; delete input.components; }
    if (empty(output)) { output.itemId = recipe.resultItemId; output.count = recipe.resultCount; }
    else output.count += recipe.resultCount;
    state.cookProgressMs = 0; completions++; changed = true; slotsChanged = true;
  }
  // Revision is an optimistic-concurrency value for item/container mutations,
  // not a progress-frame counter. Progress is conveyed by furnace_state.
  if (slotsChanged) furnace.changed();
  return { changed, slotsChanged, completedSmelts: completions };
}
/** Compatibility wrapper for call sites that only need progress changed/not changed. */
export function advanceFurnace(furnace: FurnaceBlockEntity, nowMs: number): boolean {
  return advanceFurnaceDetailed(furnace, nowMs).changed;
}

export function shouldTickFurnace(furnace: FurnaceBlockEntity): boolean {
  return furnace.isBurning || (canSmelt(furnace) && fuelsByItem.has(furnace.slots[1].itemId));
}

export class FurnaceTickService {
  private readonly active = new Set<FurnaceBlockEntity>();
  public get activeCount(): number { return this.active.size; }
  public activate(furnace: FurnaceBlockEntity): void { if (shouldTickFurnace(furnace)) this.active.add(furnace); }
  public deactivate(furnace: FurnaceBlockEntity): void { this.active.delete(furnace); }
  public async tick(nowMs: number,
      runExclusive: <T>(furnace: FurnaceBlockEntity, operation: () => Promise<T>) => Promise<T>,
      changed: (furnace: FurnaceBlockEntity, slotsChanged: boolean, completedSmelts: number) => void): Promise<void> {
    // Re-enter each furnace through the same operation queue used by player
    // moves and destruction. Item-changing fuel/smelt steps can therefore
    // never race a container request, while different furnaces still run in
    // parallel.
    await Promise.all([...this.active].map(furnace => runExclusive(furnace, async () => {
      const result = advanceFurnaceDetailed(furnace, nowMs);
      if (result.changed) changed(furnace, result.slotsChanged, result.completedSmelts);
      if (!shouldTickFurnace(furnace)) this.active.delete(furnace);
    })));
  }
}
