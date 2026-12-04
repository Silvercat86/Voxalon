import type { CompoundTag } from "./item-tags";

export const NETHERITE_SCRAP_ITEM_ID = 1807;
export const LEGACY_METEOR_SHARD_ITEM_ID = 1900;

/** The marker, rather than the ordinary scrap ID or its visible name, identifies event loot. */
export function meteorScrapComponents(): CompoundTag {
  return { type: "compound", value: {
    "game:meteor_trophy": { type: "string", value: "meteor" },
    "game:custom_name": { type: "string", value: "Осколок метеорита" },
    "game:custom_name_en": { type: "string", value: "Meteor Shard" },
    "game:description": { type: "string", value: "Редкая добыча с метеорита. Продайте торговцу на Спавне." },
    "game:description_en": { type: "string", value: "Rare Meteor loot. Sell it to the trader at Spawn." },
    // A cosmetic enchantment ID gives the item the existing glint without combat or mining bonuses.
    "game:enchantments": { type: "list", elementType: "compound", value: [{ type: "compound", value: {
      id: { type: "string", value: "game:meteor_glint" },
      level: { type: "int", value: 1 },
    } }] },
  } };
}

export function isMeteorScrap(itemId: number, components?: CompoundTag): boolean {
  const marker = components?.value["game:meteor_trophy"];
  return itemId === NETHERITE_SCRAP_ITEM_ID && marker?.type === "string" && marker.value === "meteor";
}

/** Preserve shards already saved in inventories, chests, drops, and active events. */
export function migrateLegacyMeteorShard<T extends { itemId: number; components?: CompoundTag }>(item: T): T {
  return item.itemId === LEGACY_METEOR_SHARD_ITEM_ID || isMeteorScrap(item.itemId, item.components)
    ? { ...item, itemId: NETHERITE_SCRAP_ITEM_ID, components: meteorScrapComponents() }
    : item;
}
