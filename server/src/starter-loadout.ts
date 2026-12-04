import { StarterItemData } from "./player-inventory";
import { dynamiteComponents } from "./dynamite-profile";
import { CompoundTag } from "./item-tags";

function testEnchantments(id: string): CompoundTag {
  return { type: "compound", value: {
    "game:enchantments": { type: "list", elementType: "compound", value: [
      { type: "compound", value: {
        id: { type: "string", value: id },
        level: { type: "int", value: 1 },
      } },
    ] },
  } };
}

/** Initial inventory for a newly created player. Existing inventories are not changed. */
export const defaultStarterItems: readonly StarterItemData[] = [
  { itemId: 1102, count: 1, slot: 0 }, // stone pickaxe
  { itemId: 502, count: 1, slot: 1 }, // stone sword
  { itemId: 1702, count: 16, slot: 2 }, // food
];

/** Useful gear for local/test runs only; index.ts gates this list behind TEST_MODE=1. */
export const defaultTestLoadout: readonly StarterItemData[] = [
  { itemId: 1105, count: 1, slot: 0 }, // ordinary netherite pickaxe
  { itemId: 1105, count: 1, slot: 1, components: testEnchantments("minecraft:efficiency") },
  { itemId: 51, count: 64, slot: 2 }, // ordinary netherite block
  { itemId: 51, count: 64, slot: 3, components: testEnchantments("minecraft:unbreaking") },
  { itemId: 505, count: 1, slot: 4 }, // ordinary netherite sword
  { itemId: 505, count: 1, slot: 5, components: testEnchantments("minecraft:sharpness") },
  { itemId: 1702, count: 16, slot: 6 }, // food
  { itemId: 613, count: 1, slot: 7 },
  { itemId: 614, count: 1, slot: 8 },
  { itemId: 615, count: 1, slot: 9 },
  { itemId: 616, count: 1, slot: 10 },
  { itemId: 613, count: 1, slot: 11, components: testEnchantments("minecraft:protection") },
  { itemId: 614, count: 1, slot: 12, components: testEnchantments("minecraft:protection") },
  { itemId: 615, count: 1, slot: 13, components: testEnchantments("minecraft:protection") },
  { itemId: 616, count: 1, slot: 14, components: testEnchantments("minecraft:protection") },
  { itemId: 50, count: 64, slot: 15 }, // ordinary dynamite
  { itemId: 50, count: 64, slot: 16, components: dynamiteComponents("white") },
  { itemId: 50, count: 64, slot: 17, components: dynamiteComponents("black") },
  { itemId: 1205, count: 1, slot: 18 }, // ordinary netherite axe
  { itemId: 1205, count: 1, slot: 19, components: testEnchantments("minecraft:efficiency") },
  { itemId: 1305, count: 1, slot: 20 }, // ordinary netherite shovel
  { itemId: 1305, count: 1, slot: 21, components: testEnchantments("minecraft:efficiency") },
  { itemId: 1405, count: 1, slot: 22 }, // ordinary netherite hoe
  { itemId: 1405, count: 1, slot: 23, components: testEnchantments("minecraft:efficiency") },
];
