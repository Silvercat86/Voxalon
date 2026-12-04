import { CompoundTag } from "./item-tags";
import type { ClaimTier } from "./claim-store";
import { DIAMOND_BLOCK_ID, GOLD_BLOCK_ID, REGION_CORE_BLOCK_ID, regionCoreComponents } from "./region-core-item";
import { dynamiteComponents } from "./dynamite-profile";
import { enchantmentComponents } from "./enchantments";
import { meteorScrapComponents, NETHERITE_SCRAP_ITEM_ID } from "./meteor-scrap";

/**
 * Server-owned shop offers. The client receives these for presentation only;
 * all prices and item quantities are validated again by shop-service.
 */
export interface ShopListing {
  id: string;
  title: string;
  titleEn: string;
  itemId: number;
  count: number;
  buyCoins: number;
  buyRubies: number;
  sellCoins: number;
  components?: CompoundTag;
}

function configuredPrice(name: string, fallback: number): number {
  const raw = process.env[name];
  if (raw === undefined || raw.trim() === "") return fallback;
  const value = Number(raw);
  if (!Number.isSafeInteger(value) || value < 0) throw new Error(`${name} must be a non-negative integer`);
  return value;
}
const prices = {
  coalSell: configuredPrice("PRICE_COAL_SELL", 3), ironSell: configuredPrice("PRICE_IRON_SELL", 10),
  goldSell: configuredPrice("PRICE_GOLD_SELL", 25), diamondSell: configuredPrice("PRICE_DIAMOND_SELL", 100),
  ironPickaxe: configuredPrice("PRICE_IRON_PICKAXE", 250), ironSword: configuredPrice("PRICE_IRON_SWORD", 300),
  ironChestplate: configuredPrice("PRICE_IRON_CHESTPLATE", 400),
  goldRegionCore: configuredPrice("PRICE_REGION_CORE_GOLD", 100),
  diamondRegionCore: configuredPrice("PRICE_REGION_CORE_DIAMOND", 250),
  netheriteRegionCore: configuredPrice("PRICE_REGION_CORE", 500),
  dynamite: configuredPrice("PRICE_DYNAMITE", 600),
  dynamiteWhite: configuredPrice("PRICE_DYNAMITE_WHITE", 1200),
  dynamiteBlack: configuredPrice("PRICE_DYNAMITE_BLACK", 1800),
  appleStack: configuredPrice("PRICE_APPLE_STACK_16", 50),
  breadStack: configuredPrice("PRICE_FOOD_STACK_16", 100),
  beefStack: configuredPrice("PRICE_BEEF_STACK_16", 160),
  obsidianStack: configuredPrice("PRICE_OBSIDIAN_STACK_16", 300),
  glassStack: configuredPrice("PRICE_GLASS_STACK_16", 20),
  oakLogStack: configuredPrice("PRICE_OAK_LOG_STACK_16", 50),
  meteorShard: configuredPrice("PRICE_METEOR_SHARD", 500),
};

const gearPrice = (tier: string, part: string, fallback: number): number =>
  configuredPrice(`PRICE_${tier.toUpperCase()}_${part.toUpperCase()}`, fallback);

const gear = (tier: string, materialStemRu: string, materialEn: string, multiplier: number,
  ids: readonly number[]): ShopListing[] => {
  const parts = [
    ["pickaxe", "кирка", "Pickaxe", 250], ["axe", "топор", "Axe", 250],
    ["shovel", "лопата", "Shovel", 150], ["sword", "меч", "Sword", 300],
    ["helmet", "шлем", "Helmet", 250], ["chestplate", "нагрудник", "Chestplate", 400],
    ["leggings", "поножи", "Leggings", 350], ["boots", "ботинки", "Boots", 200],
  ] as const;
  return parts.map(([part, partRu, partEn, base], index) => ({
    id: `${tier}_${part}`,
    title: tier === "diamond" ? `${partRu[0].toUpperCase()}${partRu.slice(1)} ангела` :
      tier === "netherite" ? `${partRu[0].toUpperCase()}${partRu.slice(1)} демона` :
      `${materialStemRu}${part === "pickaxe" || part === "shovel" ? "ая" :
      part === "leggings" || part === "boots" ? "ые" : "ый"} ${partRu}`,
    titleEn: tier === "diamond" ? `Angel ${partEn}` :
      tier === "netherite" ? `Demon ${partEn}` : `${materialEn} ${partEn}`,
    itemId: ids[index], count: 1,
    buyCoins: gearPrice(tier, part, part === "pickaxe" && tier === "iron" ? prices.ironPickaxe :
      part === "sword" && tier === "iron" ? prices.ironSword :
      part === "chestplate" && tier === "iron" ? prices.ironChestplate : base * multiplier),
    buyRubies: 0, sellCoins: 0,
    ...((tier === "diamond" || tier === "netherite") ? { components: enchantmentComponents(
      index >= 4 ? "minecraft:protection" : part === "sword" ? "minecraft:sharpness" : "minecraft:efficiency",
      tier === "diamond" ? 2 : 4, {
        "game:custom_name": { type: "string", value: `${partRu[0].toUpperCase()}${partRu.slice(1)} ${tier === "diamond" ? "ангела" : "демона"}` },
        "game:custom_name_en": { type: "string", value: `${tier === "diamond" ? "Angel" : "Demon"} ${partEn}` },
        "game:description": { type: "string", value: `${index >= 4 ? "Защита" : part === "sword" ? "Острота" : "Эффективность"} ${tier === "diamond" ? "II" : "IV"}` },
        "game:description_en": { type: "string", value: `${index >= 4 ? "Protection" : part === "sword" ? "Sharpness" : "Efficiency"} ${tier === "diamond" ? "II" : "IV"}` },
      }) } : {}),
  }));
};

/** Reserved for server-owned empty cells if the catalog layout needs them again. */
export const shopBuySeparatorsAfter = new Set<string>();
export const meteorShardTraderListing: ShopListing = {
  id: "meteor_shard", title: "Осколок метеорита", titleEn: "Meteor Shard", itemId: NETHERITE_SCRAP_ITEM_ID,
  count: 1, buyCoins: 0, buyRubies: 0, sellCoins: prices.meteorShard,
  components: meteorScrapComponents(),
};

const regionCoreListing = (tier: ClaimTier, id: string, title: string, titleEn: string, itemId: number, buyCoins: number): ShopListing => ({
  id, title, titleEn, itemId, count: 1, buyCoins, buyRubies: 0, sellCoins: 0, components: regionCoreComponents(tier),
});

export const shopCatalog: readonly ShopListing[] = [
  { id: "apple_stack", title: "Яблоко", titleEn: "Apple", itemId: 1701, count: 16, buyCoins: prices.appleStack, buyRubies: 0, sellCoins: 0 },
  { id: "food_stack", title: "Хлеб", titleEn: "Bread", itemId: 1702, count: 16, buyCoins: prices.breadStack, buyRubies: 0, sellCoins: 0 },
  { id: "beef_stack", title: "Жареная говядина", titleEn: "Cooked Beef", itemId: 1705, count: 16, buyCoins: prices.beefStack, buyRubies: 0, sellCoins: 0 },
  { id: "obsidian_stack", title: "Обсидиан", titleEn: "Obsidian", itemId: 16, count: 16,
    buyCoins: prices.obsidianStack, buyRubies: 0, sellCoins: 0,
    components: { type: "compound", value: {
      "game:description": { type: "string", value: "Разрушается только с помощью Tier Black" },
      "game:description_en": { type: "string", value: "Can only be destroyed with Tier Black" },
    } },
  },
  regionCoreListing("gold", "region_core_gold", "Малый регион", "Small Region", GOLD_BLOCK_ID, prices.goldRegionCore),
  regionCoreListing("diamond", "region_core_diamond", "Средний регион", "Medium Region", DIAMOND_BLOCK_ID, prices.diamondRegionCore),
  regionCoreListing("netherite", "region_core", "Большой регион", "Large Region", REGION_CORE_BLOCK_ID, prices.netheriteRegionCore),
  { id: "glass_stack", title: "Стекло", titleEn: "Glass", itemId: 11, count: 16, buyCoins: prices.glassStack, buyRubies: 0, sellCoins: 0 },
  { id: "dynamite", title: "Динамит", titleEn: "Dynamite", itemId: 50, count: 1, buyCoins: prices.dynamite, buyRubies: 0, sellCoins: 0 },
  { id: "dynamite_white", title: "Динамит Tier White", titleEn: "Dynamite Tier White", itemId: 50,
    count: 1, buyCoins: prices.dynamiteWhite, buyRubies: 0, sellCoins: 0, components: dynamiteComponents("white") },
  { id: "dynamite_black", title: "Динамит Tier Black", titleEn: "Dynamite Tier Black", itemId: 50,
    count: 1, buyCoins: prices.dynamiteBlack, buyRubies: 0, sellCoins: 0, components: dynamiteComponents("black") },
  { id: "oak_log_stack", title: "Дубовое бревно", titleEn: "Oak Log", itemId: 5, count: 16, buyCoins: prices.oakLogStack, buyRubies: 0, sellCoins: 0 },
  ...gear("iron", "Железн", "Iron", 1, [1103, 1203, 1303, 503, 609, 610, 611, 612]),
  ...gear("diamond", "Алмазн", "Diamond", 4, [1104, 1204, 1304, 504, 605, 606, 607, 608]),
  ...gear("netherite", "Незеритов", "Netherite", 10, [1105, 1205, 1305, 505, 613, 614, 615, 616]),
  { id: "coal", title: "Уголь", titleEn: "Coal", itemId: 1802, count: 1, buyCoins: 0, buyRubies: 0, sellCoins: prices.coalSell },
  { id: "iron_ingot", title: "Железный слиток", titleEn: "Iron Ingot", itemId: 1803, count: 1, buyCoins: 0, buyRubies: 0, sellCoins: prices.ironSell },
  { id: "gold_ingot", title: "Золотой слиток", titleEn: "Gold Ingot", itemId: 1804, count: 1, buyCoins: 0, buyRubies: 0, sellCoins: prices.goldSell },
  { id: "diamond", title: "Алмаз", titleEn: "Diamond", itemId: 1805, count: 1, buyCoins: 0, buyRubies: 0, sellCoins: prices.diamondSell },
];

export const shopListingsById = new Map([...shopCatalog, meteorShardTraderListing].map(listing => [listing.id, listing]));
