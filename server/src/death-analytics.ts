import type { CompoundTag } from "./item-tags";

export interface DeathAnalyticsDrop { itemId: number; count: number; components?: CompoundTag; }

/** Approximate liquidation value at current server sell prices, not a replacement cost. */
export function deathAnalyticsPayload(input: {
  cause: "pvp" | "tnt";
  killerId?: string;
  victimId: string;
  hadMeteorShard: boolean;
  drops: readonly DeathAnalyticsDrop[];
  sellPrice: (drop: DeathAnalyticsDrop) => number;
  zone: string;
  position: { x: number; y: number; z: number };
  timeSinceJoinMs: number;
}): Record<string, string | number | boolean> {
  return {
    cause: input.cause,
    pvp: input.killerId !== undefined && input.killerId !== input.victimId,
    killer_id: input.killerId ?? "",
    had_meteor_shard: input.hadMeteorShard,
    dropped_stack_count: input.drops.length,
    approximate_drop_value: input.drops.reduce((total, drop) => total + Math.max(0, input.sellPrice(drop)) * drop.count, 0),
    zone: input.zone,
    x: Math.round(input.position.x), y: Math.round(input.position.y), z: Math.round(input.position.z),
    time_since_join_ms: input.timeSinceJoinMs,
  };
}
