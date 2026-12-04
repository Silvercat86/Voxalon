import { CHEST_SLOTS } from "./block-entity-store";
import { dynamiteComponents } from "./dynamite-profile";
import { enchantmentComponents, type SupportedEnchantment } from "./enchantments";
import type { CompoundTag } from "./item-tags";
import { meteorScrapComponents, NETHERITE_SCRAP_ITEM_ID } from "./meteor-scrap";
import { GOLD_BLOCK_ID, DIAMOND_BLOCK_ID, REGION_CORE_BLOCK_ID, regionCoreComponents } from "./region-core-item";

export type MeteorLoot = { itemId: number; count: number; components?: CompoundTag };
export type MeteorLootCategory = "ore" | "resource" | "tool" | "armor" |
  "dynamite" | "obsidian" | "food" | "region";

type Weighted<T> = { value: T; weight: number };
type StackOption = { itemId: number; weight: number; min: number; max: number;
  components?: () => CompoundTag };

const ores: readonly StackOption[] = [
  { itemId: 12, weight: 10, min: 8, max: 24 },
  { itemId: 13, weight: 7, min: 6, max: 18 },
  { itemId: 18, weight: 3, min: 3, max: 10 },
  { itemId: 19, weight: 1, min: 1, max: 4 },
];
const resources: readonly StackOption[] = [
  { itemId: 1802, weight: 10, min: 12, max: 32 },
  { itemId: 1803, weight: 7, min: 8, max: 24 },
  { itemId: 1804, weight: 3, min: 4, max: 16 },
  { itemId: 1805, weight: 1, min: 1, max: 6 },
];
const foods: readonly StackOption[] = [
  { itemId: 1701, weight: 9, min: 4, max: 16 },
  { itemId: 1702, weight: 8, min: 4, max: 16 },
  { itemId: 1705, weight: 7, min: 4, max: 16 },
  { itemId: 1707, weight: 1, min: 1, max: 2 },
];
const dynamites: readonly StackOption[] = [
  { itemId: 50, weight: 8, min: 1, max: 4 },
  { itemId: 50, weight: 3, min: 1, max: 2, components: () => dynamiteComponents("white") },
  { itemId: 50, weight: 1, min: 1, max: 1, components: () => dynamiteComponents("black") },
];
const regions: readonly StackOption[] = [
  { itemId: GOLD_BLOCK_ID, weight: 10, min: 1, max: 1, components: () => regionCoreComponents("gold") },
  { itemId: DIAMOND_BLOCK_ID, weight: 3, min: 1, max: 1, components: () => regionCoreComponents("diamond") },
  { itemId: REGION_CORE_BLOCK_ID, weight: 1, min: 1, max: 1, components: () => regionCoreComponents("netherite") },
];

const toolKinds: readonly { ids: readonly [number, number, number]; enchantment: SupportedEnchantment }[] = [
  { ids: [1103, 1104, 1105], enchantment: "minecraft:efficiency" },
  { ids: [1203, 1204, 1205], enchantment: "minecraft:efficiency" },
  { ids: [1303, 1304, 1305], enchantment: "minecraft:efficiency" },
  { ids: [503, 504, 505], enchantment: "minecraft:sharpness" },
];
const armorKinds: readonly (readonly [number, number, number])[] = [
  [609, 605, 613], [610, 606, 614], [611, 607, 615], [612, 608, 616],
];
// Tier index 0/1/2 is iron/diamond/netherite. Higher enchantments get lower weights.
const toolPower: readonly Weighted<{ tier: number; level: number }>[] = [
  { value: { tier: 0, level: 1 }, weight: 12 },
  { value: { tier: 0, level: 2 }, weight: 6 },
  { value: { tier: 1, level: 2 }, weight: 8 },
  { value: { tier: 1, level: 3 }, weight: 4 },
  { value: { tier: 1, level: 4 }, weight: 2 },
  { value: { tier: 2, level: 3 }, weight: 2 },
  { value: { tier: 2, level: 4 }, weight: 1 },
  { value: { tier: 2, level: 5 }, weight: .25 },
];
const armorPower: readonly Weighted<{ tier: number; level: number }>[] = [
  { value: { tier: 0, level: 1 }, weight: 10 },
  { value: { tier: 0, level: 2 }, weight: 5 },
  { value: { tier: 1, level: 2 }, weight: 7 },
  { value: { tier: 1, level: 3 }, weight: 3 },
  { value: { tier: 1, level: 4 }, weight: 1 },
  { value: { tier: 2, level: 2 }, weight: 1.5 },
  { value: { tier: 2, level: 3 }, weight: .7 },
  { value: { tier: 2, level: 4 }, weight: .2 },
];

export const METEOR_LOOT_CATEGORIES: readonly MeteorLootCategory[] = [
  "ore", "resource", "tool", "armor", "dynamite", "obsidian", "food", "region",
];

/** Roll once at event creation; the complete slot layout is persisted in the event manifest. */
export function generateMeteorChestLoot(random: () => number = Math.random): MeteorLoot[] {
  const trophySlot = Math.floor(random() * CHEST_SLOTS);
  return Array.from({ length: CHEST_SLOTS }, (_, slot) => {
    if (slot === trophySlot)
      return { itemId: NETHERITE_SCRAP_ITEM_ID, count: 1, components: meteorScrapComponents() };
    if (random() < .2) return { itemId: 0, count: 0 };
    const category = METEOR_LOOT_CATEGORIES[Math.floor(random() * METEOR_LOOT_CATEGORIES.length)];
    return rollMeteorCategory(category, random);
  });
}

export function rollMeteorCategory(category: MeteorLootCategory, random: () => number = Math.random): MeteorLoot {
  switch (category) {
    case "ore": return rollStack(ores, random);
    case "resource": return rollStack(resources, random);
    case "dynamite": return rollStack(dynamites, random);
    case "food": return rollStack(foods, random);
    case "region": return rollStack(regions, random);
    case "obsidian": return { itemId: 16, count: randomCount(4, 16, random) };
    case "tool": {
      const kind = toolKinds[Math.floor(random() * toolKinds.length)];
      const power = weightedPick(toolPower, random);
      return { itemId: kind.ids[power.tier], count: 1,
        components: enchantmentComponents(kind.enchantment, power.level) };
    }
    case "armor": {
      const kind = armorKinds[Math.floor(random() * armorKinds.length)];
      const power = weightedPick(armorPower, random);
      return { itemId: kind[power.tier], count: 1,
        components: enchantmentComponents("minecraft:protection", power.level) };
    }
  }
}

function rollStack(options: readonly StackOption[], random: () => number): MeteorLoot {
  const option = weightedPick(options.map(({ weight, ...value }) => ({ value, weight })), random);
  return { itemId: option.itemId, count: randomCount(option.min, option.max, random),
    ...(option.components === undefined ? {} : { components: option.components() }) };
}

function weightedPick<T>(options: readonly Weighted<T>[], random: () => number): T {
  const total = options.reduce((sum, option) => sum + option.weight, 0);
  let target = random() * total;
  for (const option of options) {
    target -= option.weight;
    if (target < 0) return option.value;
  }
  return options[options.length - 1].value;
}

function randomCount(min: number, max: number, random: () => number): number {
  return min + Math.floor(random() * (max - min + 1));
}
