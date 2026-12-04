import { CompoundTag } from "./item-tags";
import type { ClaimTier } from "./claim-store";

export const GOLD_BLOCK_ID = 47;
export const DIAMOND_BLOCK_ID = 48;
export const REGION_CORE_BLOCK_ID = 51;

export function regionCoreTier(itemId: number, components?: CompoundTag): ClaimTier | undefined {
  const marker = components?.value["game:region_core"];
  if (marker?.type !== "string") return undefined;
  if (itemId === GOLD_BLOCK_ID && marker.value === "gold") return "gold";
  if (itemId === DIAMOND_BLOCK_ID && marker.value === "diamond") return "diamond";
  if (itemId === REGION_CORE_BLOCK_ID && marker.value === "netherite") return "netherite";
  return undefined;
}

export function isRegionCore(itemId: number, components?: CompoundTag): boolean {
  return regionCoreTier(itemId, components) !== undefined;
}

const descriptions: Record<ClaimTier, { name: string; nameEn: string; size: number }> = {
  gold: { name: "Малый регион", nameEn: "Small Region", size: 9 },
  diamond: { name: "Средний регион", nameEn: "Medium Region", size: 15 },
  netherite: { name: "Большой регион", nameEn: "Large Region", size: 21 },
};

export function regionCoreComponents(tier: ClaimTier): CompoundTag {
  const details = descriptions[tier];
  return { type: "compound", value: {
    "game:region_core": { type: "string", value: tier },
    "game:custom_name": { type: "string", value: details.name },
    "game:custom_name_en": { type: "string", value: details.nameEn },
    "game:description": { type: "string", value: `Создаёт защищённый регион ${details.size}×${details.size}×${details.size} при установке.` },
    "game:description_en": { type: "string", value: `Creates a protected ${details.size}×${details.size}×${details.size} region when placed.` },
  } };
}
