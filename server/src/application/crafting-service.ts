import { RecipeContentDefinition } from "../content-registry";
import { InventorySlotChange, PlayerInventory } from "../player-inventory";
import { PlayerLifeState } from "../player-state-store";
import { isRegionCore } from "../region-core-item";

export interface CraftingRuntime {
  joined: boolean;
  lifeState: PlayerLifeState;
  lastCraftAt: number;
  inventory: PlayerInventory;
}

export type CraftingResult =
  | { kind: "rejected"; code: "invalid_state" | "rate_limited" | "conflict"; message: string }
  | { kind: "applied"; recipeId: string; count: number; changes: InventorySlotChange[] };

/** Validates and applies a crafting operation without knowing about JSON/WebSockets. */
export function performCraft(
  runtime: CraftingRuntime,
  payload: unknown,
  now: number,
  recipes: ReadonlyMap<string, RecipeContentDefinition>,
): CraftingResult {
  if (!runtime.joined || runtime.lifeState !== "alive")
    return { kind: "rejected", code: "invalid_state", message: "Player is waiting to respawn" };
  const request = (payload ?? {}) as { recipeId?: unknown; count?: unknown; station?: unknown };
  const recipeId = typeof request.recipeId === "string" ? request.recipeId : "";
  const count = request.count === undefined ? 1 : request.count;
  const recipe = recipes.get(recipeId);
  if (recipe !== undefined && isRegionCore(recipe.result.itemId, recipe.result.components))
    return { kind: "rejected", code: "invalid_state", message: "Region Cores can only be purchased from the shop" };
  if (recipe === undefined || !Number.isInteger(count) || (count as number) <= 0 || (count as number) > 64) {
    return { kind: "rejected", code: "invalid_state", message: "Invalid crafting request" };
  }
  if (now - runtime.lastCraftAt < 75)
    return { kind: "rejected", code: "rate_limited", message: "Crafting too quickly" };
  const changes = runtime.inventory.craft(recipe.ingredients, recipe.result, count as number);
  if (changes === null)
    return { kind: "rejected", code: "conflict", message: "Missing ingredients or inventory capacity" };
  runtime.lastCraftAt = now;
  return { kind: "applied", recipeId, count: count as number, changes };
}
