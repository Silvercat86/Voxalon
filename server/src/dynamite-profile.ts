import { CompoundTag } from "./item-tags";

export type DynamiteTier = "normal" | "white" | "black";
export interface ExplosionProfile { power: number; resistanceCap?: number; }

export const EXPLOSION_PROFILES: Readonly<Record<DynamiteTier, Readonly<ExplosionProfile>>> = {
  normal: { power: 4 },
  white: { power: 6 },
  black: { power: 4, resistanceCap: 6 },
};

export const DYNAMITE_FUSE_MS: Readonly<Record<DynamiteTier, number>> = {
  normal: 3000,
  white: 4500,
  black: 4500,
};

export function dynamiteTier(itemId: number, components?: CompoundTag): DynamiteTier {
  if (itemId !== 50) return "normal";
  const marker = components?.value["game:dynamite_tier"];
  return marker?.type === "string" && (marker.value === "white" || marker.value === "black")
    ? marker.value : "normal";
}

export function dynamiteComponents(tier: "white" | "black"): CompoundTag {
  const white = tier === "white";
  return { type: "compound", value: {
    "game:dynamite_tier": { type: "string", value: tier },
    "game:custom_name": { type: "string", value: white ? "Динамит Tier White" : "Динамит Tier Black" },
    "game:custom_name_en": { type: "string", value: white ? "Dynamite Tier White" : "Dynamite Tier Black" },
    "game:description": { type: "string", value: white ? "Увеличенная воронка. Обсидиан не разрушает." : "Обычная воронка. Разрушает обсидиан." },
    "game:description_en": { type: "string", value: white ? "Larger crater. Does not break obsidian." : "Normal crater. Breaks obsidian." },
  } };
}
