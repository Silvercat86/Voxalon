import type { Claim } from "./claim-store";
import type { ShopListing } from "./shop-catalog";
import type { CompoundTag } from "./item-tags";
import { isMeteorScrap } from "./meteor-scrap";

/** Catalog-based replacement/liquidation estimate; unknown items intentionally remain zero. */
export function estimatedRaidLootValue(itemId: number, count: number,
    listings: readonly ShopListing[], shardListing: ShopListing, components?: CompoundTag): number {
  if (count <= 0) return 0;
  const listing = isMeteorScrap(itemId, components) ? shardListing :
    listings.find(candidate => candidate.itemId === itemId);
  return listing === undefined ? 0 :
    count * Math.max(listing.sellCoins, listing.buyCoins) / Math.max(1, listing.count);
}

/** Attribute only an outsider's access during the server-authoritative breach window. */
export function raidLootContext(claim: Claim | undefined, actorId: string, now: number,
    breachDurationMs: number): Record<string, string | number> | undefined {
  if (!claim || claim.ownerId === actorId || claim.memberIds.includes(actorId) ||
      (claim.breachedUntil ?? 0) <= now) return undefined;
  return {
    victim_id: claim.ownerId,
    core_tier: claim.tier,
    breach_id: `${claim.ownerId}:${claim.center.x}:${claim.center.y}:${claim.center.z}:${claim.breachedUntil}`,
    region_x: claim.center.x, region_y: claim.center.y, region_z: claim.center.z,
    time_since_breach_ms: Math.max(0, breachDurationMs - (claim.breachedUntil! - now)),
  };
}
