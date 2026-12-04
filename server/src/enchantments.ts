import { CompoundTag, ItemTag } from "./item-tags";

export type SupportedEnchantment = "minecraft:sharpness" | "minecraft:protection" | "minecraft:efficiency";
const maximumLevel: Record<SupportedEnchantment, number> = {
  "minecraft:sharpness": 5,
  "minecraft:protection": 4,
  "minecraft:efficiency": 5,
};

export function enchantmentComponents(id: SupportedEnchantment, level: number,
  extra: Record<string, ItemTag> = {}): CompoundTag {
  if (!Number.isInteger(level) || level < 1 || level > maximumLevel[id]) throw new Error("Invalid enchantment level");
  return { type: "compound", value: { ...extra, "game:enchantments": {
    type: "list", elementType: "compound", value: [{ type: "compound", value: {
      id: { type: "string", value: id }, level: { type: "int", value: level },
    } }],
  } } };
}

/** Reads both the project's typed NBT list and Minecraft's levels component. */
export function enchantmentLevel(components: CompoundTag | undefined, id: SupportedEnchantment): number {
  for (const key of ["game:enchantments", "minecraft:enchantments"]) {
    const tag = components?.value[key];
    if (tag?.type === "list") {
      for (const entry of tag.value) {
        if (entry.type !== "compound" || entry.value.id?.type !== "string" || entry.value.id.value !== id) continue;
        const level = validLevel(entry.value.level, id);
        if (level > 0) return level;
      }
    } else if (tag?.type === "compound") {
      const levels = tag.value.levels?.type === "compound" ? tag.value.levels : tag;
      const level = validLevel(levels.value[id], id);
      if (level > 0) return level;
    }
  }
  return 0;
}

function validLevel(tag: ItemTag | undefined, id: SupportedEnchantment): number {
  return tag?.type === "int" && Number.isInteger(tag.value) && tag.value >= 1 && tag.value <= maximumLevel[id]
    ? tag.value : 0;
}

/** Java combat: +1 damage at Sharpness I, +0.5 for each further level. */
export function sharpnessBonus(level: number): number { return level > 0 ? .5 * level + .5 : 0; }

/** Generic Protection: four percentage points per level, capped at 80%. */
export function protectionMultiplier(totalLevels: number): number {
  return 1 - Math.min(20, Math.max(0, totalLevels)) * .04;
}
