import type { InventorySlotData } from "./player-inventory";
import { isMeteorScrap } from "./meteor-scrap";

export interface DeathDropPolicy {
  inventorySlotDropChance: number;
  armorPieceDropChance: number;
  protectedItemIds: ReadonlySet<number>;
  guaranteedDropItem?: (item: InventorySlotData) => boolean;
}

function readChance(name: string, fallback: number): number {
  const value = process.env[name];
  if (value === undefined || value.trim() === "") return fallback / 100;
  const percent = Number(value);
  if (!Number.isInteger(percent) || percent < 0 || percent > 100)
    throw new Error(`${name} must be an integer from 0 to 100`);
  return percent / 100;
}

/** Server-owned per-stack/per-armor-piece drop chances. Hotbar slots 1–3 are fixed safe slots. */
const inventorySlotDropChance = readChance("DEATH_INVENTORY_DROP_CHANCE_PERCENT", 50);
const armorPieceDropChance = readChance("DEATH_ARMOR_DROP_CHANCE_PERCENT", 0);
if (inventorySlotDropChance > 0 && armorPieceDropChance >= inventorySlotDropChance)
  throw new Error("DEATH_ARMOR_DROP_CHANCE_PERCENT must be lower than DEATH_INVENTORY_DROP_CHANCE_PERCENT when inventory drops are enabled");

export const deathDropPolicy: DeathDropPolicy = {
  inventorySlotDropChance, armorPieceDropChance,
  protectedItemIds: new Set([601, 602, 603, 604, 605, 606, 607, 608, 609, 610, 611, 612, 613, 614, 615, 616,
    1100, 1101, 1102, 1103, 1104, 1105, 1200, 1201, 1202, 1203, 1204,
    1205, 1300, 1301, 1302, 1303, 1304, 1305, 1405, 500, 501, 502, 503, 504, 505]),
  guaranteedDropItem: item => isMeteorScrap(item.itemId, item.components),
};
