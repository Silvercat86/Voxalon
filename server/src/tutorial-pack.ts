import { readFileSync } from "node:fs";
import { resolve } from "node:path";

export interface TutorialStep {
  id: string;
  textI18n: { ru: string; en: string };
  mobileTextI18n?: { ru: string; en: string };
  condition: "move_distance" | "inventory_item" | "inventory_component" | "inventory_region_core" | "shop_action" | "region_created";
  amount?: number;
  itemIds?: number[];
  componentKey?: string;
  componentValue?: string;
  windowId?: string;
  listingId?: string;
}

export interface TutorialPack {
  id: string;
  version: number;
  tutorialHintI18n?: { ru: string; en: string };
  tutorialHintMobileI18n?: { ru: string; en: string };
  steps: TutorialStep[];
}

const packPath = process.env.TUTORIAL_PACK_PATH ?? resolve(process.cwd(), "content/Tutorial/pack.json");
const identifier = /^[a-z0-9][a-z0-9_-]{0,63}$/;
const validLocalized = (value: unknown, maxLength: number): boolean => {
  if (value === null || typeof value !== "object") return false;
  const text = value as { ru?: unknown; en?: unknown };
  return typeof text.ru === "string" && typeof text.en === "string" &&
    !!text.ru.trim() && !!text.en.trim() &&
    text.ru.length <= maxLength && text.en.length <= maxLength;
};

/** Read on request so an operator can replace the mounted pack without restarting the game server. */
export function loadTutorialPack(): TutorialPack {
  const bytes = readFileSync(packPath);
  if (bytes.length > 32_768) throw new Error("Tutorial pack is too large");
  const value = JSON.parse(bytes.toString("utf8")) as TutorialPack;
  if (!value || !identifier.test(value.id) || !Number.isSafeInteger(value.version) || value.version < 1 ||
      !Array.isArray(value.steps) || value.steps.length < 1 || value.steps.length > 24)
    throw new Error("Invalid tutorial pack header");
  if ((value.tutorialHintI18n !== undefined && !validLocalized(value.tutorialHintI18n, 120)) ||
      (value.tutorialHintMobileI18n !== undefined && !validLocalized(value.tutorialHintMobileI18n, 120)))
    throw new Error("Invalid tutorial hint");
  const seen = new Set<string>();
  for (const step of value.steps) {
    if (!step || !identifier.test(step.id) || seen.has(step.id) ||
        !validLocalized(step.textI18n, 400) ||
        (step.mobileTextI18n !== undefined && !validLocalized(step.mobileTextI18n, 400)))
      throw new Error("Invalid tutorial step");
    seen.add(step.id);
    if (step.condition === "move_distance") {
      if (!Number.isInteger(step.amount) || step.amount! < 1 || step.amount! > 100)
        throw new Error("Invalid movement goal");
    } else if (step.condition === "inventory_item" || step.condition === "inventory_component") {
      if (!Array.isArray(step.itemIds) || step.itemIds.length < 1 || step.itemIds.length > 32 ||
          step.itemIds.some(id => !Number.isInteger(id) || id < 1 || id > 65535) ||
          !Number.isInteger(step.amount) || step.amount! < 1 || step.amount! > 64)
        throw new Error("Invalid inventory goal");
      if (step.condition === "inventory_component" &&
          (typeof step.componentKey !== "string" || step.componentKey.length > 80 ||
           !step.componentKey.startsWith("game:") || typeof step.componentValue !== "string" ||
           step.componentValue.length > 80))
        throw new Error("Invalid component goal");
    } else if (step.condition === "inventory_region_core") {
      if (step.amount !== 1) throw new Error("Invalid Region Core inventory goal");
    } else if (step.condition === "region_created") {
      // The client advances only after the server confirms creation of its claim.
    } else if (step.condition === "shop_action") {
      if ((step.windowId !== "shop.buy" && step.windowId !== "shop.sell") ||
          (step.listingId !== undefined && (typeof step.listingId !== "string" || !identifier.test(step.listingId))))
        throw new Error("Invalid shop goal");
    } else throw new Error("Unsupported tutorial condition");
  }
  return value;
}
