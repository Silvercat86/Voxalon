import { InventorySlotChange, PlayerInventory } from "../player-inventory";
import { PlayerLifeState } from "../player-state-store";
import { meteorShardTraderListing, ShopListing } from "../shop-catalog";

export interface ShopRuntime {
  joined: boolean;
  lifeState: PlayerLifeState;
  inventory: PlayerInventory;
  coins: number;
  rubies: number;
  lastShopAt: number;
}

export type ShopResult =
  | { kind: "rejected"; code: "invalid_state" | "rate_limited" | "conflict"; message: string }
  | { kind: "applied"; listingId: string; mode: "buy" | "sell"; changes: InventorySlotChange[]; coins: number; rubies: number };

/** Applies one fixed-price shop operation. Prices are never accepted from the client. */
export function performShopTransaction(
  runtime: ShopRuntime,
  payload: unknown,
  now: number,
  listings: ReadonlyMap<string, ShopListing>,
  allowMeteorSaleAtSpawn = false,
): ShopResult {
  if (!runtime.joined || runtime.lifeState !== "alive")
    return { kind: "rejected", code: "invalid_state", message: "Player is waiting to respawn" };
  if (now - runtime.lastShopAt < 100)
    return { kind: "rejected", code: "rate_limited", message: "Shop is being used too quickly" };

  const request = (payload ?? {}) as { listingId?: unknown; mode?: unknown; quantity?: unknown };
  const listing = typeof request.listingId === "string" ? listings.get(request.listingId) : undefined;
  const mode = request.mode;
  if (listing === undefined || (mode !== "buy" && mode !== "sell"))
    return { kind: "rejected", code: "invalid_state", message: "Invalid shop request" };
  if (listing.id === meteorShardTraderListing.id && (mode === "buy" || !allowMeteorSaleAtSpawn))
    return { kind: "rejected", code: "invalid_state", message: "Meteor Shards can only be sold at Spawn" };
  const requestedQuantity = request.quantity === undefined ? 1 : request.quantity;
  if (!Number.isInteger(requestedQuantity) || (requestedQuantity as number) < 0 ||
      (mode === "buy" && requestedQuantity !== 1) ||
      (mode === "sell" && requestedQuantity !== 0 && requestedQuantity !== 1 && requestedQuantity !== 64))
    return { kind: "rejected", code: "invalid_state", message: "Invalid shop quantity" };

  let changes: InventorySlotChange[] | null;
  if (mode === "buy") {
    if (runtime.coins < listing.buyCoins || runtime.rubies < listing.buyRubies)
      return { kind: "rejected", code: "conflict", message: "Not enough currency" };
    changes = runtime.inventory.add(listing.itemId, listing.count, listing.components);
    if (changes === null)
      return { kind: "rejected", code: "conflict", message: "Inventory is full" };
    runtime.coins -= listing.buyCoins;
    runtime.rubies -= listing.buyRubies;
  } else {
    if (listing.sellCoins <= 0)
      return { kind: "rejected", code: "invalid_state", message: "This item cannot be sold" };
    const availableItems = listing.components === undefined
      ? runtime.inventory.count(listing.itemId)
      : runtime.inventory.count(listing.itemId, listing.components);
    const saleUnits = requestedQuantity === 0
      ? Math.floor(availableItems / listing.count)
      : requestedQuantity as number;
    if (saleUnits <= 0 || saleUnits > Math.floor(availableItems / listing.count))
      return { kind: "rejected", code: "conflict", message: "Not enough items to sell" };
    const itemCount = listing.count * saleUnits;
    const earnedCoins = listing.sellCoins * saleUnits;
    if (!Number.isSafeInteger(itemCount) || !Number.isSafeInteger(earnedCoins))
      return { kind: "rejected", code: "invalid_state", message: "Invalid shop quantity" };
    changes = runtime.inventory.remove(listing.itemId, itemCount, listing.components);
    if (changes === null)
      return { kind: "rejected", code: "conflict", message: "Not enough items to sell" };
    runtime.coins = Math.min(Number.MAX_SAFE_INTEGER, runtime.coins + earnedCoins);
  }

  runtime.lastShopAt = now;
  return { kind: "applied", listingId: listing.id, mode, changes, coins: runtime.coins, rubies: runtime.rubies };
}
