import { lootTablesByBlockId } from "./content-registry";

export interface ResolvedLootStack { itemId: number; count: number; }

export function resolveBlockLoot(voxel: number, random: () => number = Math.random): ResolvedLootStack[] {
  const table = lootTablesByBlockId.get(voxel & 0xff);
  if (table === undefined) return [];
  const result: ResolvedLootStack[] = [];
  for (const pool of table.pools) for (let roll = 0; roll < pool.rolls; roll++) {
    for (const entry of pool.entries) {
      if (random() > entry.chance) continue;
      const count = entry.minCount + Math.floor(random() * (entry.maxCount - entry.minCount + 1));
      const existing = result.find(value => value.itemId === entry.itemId);
      if (existing === undefined) result.push({ itemId: entry.itemId, count }); else existing.count += count;
    }
  }
  return result;
}
