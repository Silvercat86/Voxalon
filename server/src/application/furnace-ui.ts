import type { FurnaceBlockEntity } from "../block-entity-store";
import type { PrimitiveUiPack, ServerUiPrimitivePayload, ServerUiWindowPayload } from "./server-ui-service";

export const furnaceWindowId = "server.furnace";

/** Build the furnace screen from live server state and authoritative container addresses. */
export function furnaceUiPack(base: PrimitiveUiPack, containerId: number, furnace: FurnaceBlockEntity,
  supportsChrome = false, supportsFlexibleCanvas = false, supportsFilledImage = false): PrimitiveUiPack {
  const primitives: ServerUiPrimitivePayload[] = [];
  const slotSize = supportsFlexibleCanvas ? 140 : 78;
  const gap = supportsFlexibleCanvas ? 4 : 8;
  const panelWidth = supportsFlexibleCanvas ? 1566 : 1100;
  const panelHeight = supportsFlexibleCanvas ? 720 : 550;
  const inventoryX = supportsFlexibleCanvas ? 36 : 28;
  const sectionWidth = 6 * slotSize + 5 * gap;
  const furnaceX = inventoryX + sectionWidth + (supportsFlexibleCanvas ? 112 : 52);
  const contentTop = supportsFlexibleCanvas ? 100 : 140;
  const hotbarTop = supportsFlexibleCanvas ? 540 : 440;
  const slot = (id: string, kind: "player_inventory" | "furnace", address: number,
    index: number, x: number, y: number): ServerUiPrimitivePayload => ({
    id, kind: "item_slot", x, y, width: slotSize, height: slotSize,
    text: "", fontSize: supportsFlexibleCanvas ? 32 : 20,
    containerKind: kind, containerId: address, slot: index,
  });

  for (let index = 0; index < 18; index++)
    primitives.push(slot(`inventory.${index}`, "player_inventory", 0, index + 6,
      inventoryX + (index % 6) * (slotSize + gap), contentTop + Math.floor(index / 6) * (slotSize + gap)));
  for (let index = 0; index < 6; index++)
    primitives.push(slot(`hotbar.${index}`, "player_inventory", 0, index,
      inventoryX + index * (slotSize + gap), hotbarTop));

  const furnaceSlotX = furnaceX + (supportsFlexibleCanvas ? 0 : 10);
  const outputX = furnaceX + (supportsFlexibleCanvas ? 306 : 392);
  const fuelTop = supportsFlexibleCanvas ? 338 : 250;
  const burnTimerX = supportsFlexibleCanvas ? furnaceSlotX : furnaceSlotX - 16;
  const burnTimerY = supportsFlexibleCanvas ? 490 : 425;
  primitives.push(
    slot("furnace.input", "furnace", containerId, 0, furnaceSlotX, contentTop),
    slot("furnace.fuel", "furnace", containerId, 1, furnaceSlotX, fuelTop),
    slot("furnace.output", "furnace", containerId, 2, outputX, contentTop),
  );
  const label = (id: string, ru: string, en: string, x: number, width: number): ServerUiPrimitivePayload => ({
    id, kind: "text", x, y: supportsFlexibleCanvas ? 34 : 90,
    width, height: supportsFlexibleCanvas ? 52 : 45, text: ru,
    textI18n: { ru, en }, fontSize: supportsFlexibleCanvas ? 34 : 32, align: "center",
  });
  primitives.push(
    label("inventory.title", "Инвентарь", "Inventory", inventoryX, sectionWidth),
    label("furnace.title", "Печь", "Furnace", furnaceX, supportsFlexibleCanvas ? 446 : 500),
    ...(!supportsFlexibleCanvas ? [{ id: "hotbar.title", kind: "text" as const,
      x: inventoryX, y: 397, width: sectionWidth, height: 38,
      text: "Панель быстрого доступа", textI18n: { ru: "Панель быстрого доступа", en: "Hotbar" },
      fontSize: 22, align: "center" as const }] : []),
    { id: "furnace.arrow", kind: supportsFilledImage ? "filled_image" : "image",
      x: supportsFlexibleCanvas ? furnaceX + 152 : furnaceX + 150,
      y: supportsFlexibleCanvas ? 120 : 150,
      width: supportsFlexibleCanvas ? 142 : 120,
      height: supportsFlexibleCanvas ? 100 : 82,
      text: "", fontSize: 0, asset: "furnace_arrow",
      ...(supportsFilledImage ? { value: Math.min(furnace.state.cookProgressMs, furnace.state.cookTotalMs),
        min: 0, max: Math.max(1, furnace.state.cookTotalMs),
        fillRate: furnace.isBurning && furnace.state.cookTotalMs > 0 ? 1000 : 0,
        fillDirection: "left_to_right" as const, backgroundColor: "#FFFFFF47" } : {}) },
    { id: "furnace.fire", kind: supportsFilledImage ? "filled_image" : "image",
      x: supportsFlexibleCanvas ? furnaceSlotX + 43 : furnaceSlotX + 14,
      y: supportsFlexibleCanvas ? 248 : 345,
      width: supportsFlexibleCanvas ? 54 : 50,
      height: supportsFlexibleCanvas ? 82 : 72,
      text: "", fontSize: 0, asset: "furnace_fire",
      ...(supportsFilledImage ? { value: Math.min(furnace.state.burnRemainingMs, furnace.state.burnTotalMs),
        min: 0, max: Math.max(1, furnace.state.burnTotalMs),
        fillRate: furnace.isBurning ? -1000 : 0,
        fillDirection: "bottom_to_top" as const, backgroundColor: "#FFFFFF47" } : {}) },
    ...(!supportsFilledImage && furnace.state.cookTotalMs > 0 ? [{
      id: "furnace.cook.timer", kind: "timer" as const, x: furnaceX + 135, y: 250,
      width: 170, height: 34, text: "Готовность: ", fontSize: 20,
      endsAt: Date.now() + Math.max(0, furnace.state.cookTotalMs - furnace.state.cookProgressMs),
    }] : supportsFilledImage ? [] : [{
      id: "furnace.cook.idle", kind: "text" as const, x: furnaceX + 135, y: 250,
      width: 170, height: 34, text: "Нет продукта", fontSize: 20,
    }]),
    ...(!supportsFilledImage && furnace.state.burnRemainingMs > 0 ? [{
      id: "furnace.burn.timer", kind: "timer" as const, x: burnTimerX, y: burnTimerY,
      width: 110, height: 34, text: "Огонь: ", fontSize: 20,
      endsAt: Date.now() + furnace.state.burnRemainingMs,
    }] : supportsFilledImage ? [] : [{
      id: "furnace.burn.idle", kind: "text" as const, x: burnTimerX, y: burnTimerY,
      width: 110, height: 34, text: "Нет огня", fontSize: 20,
    }]),
  );

  const window: ServerUiWindowPayload = {
    id: furnaceWindowId, template: "primitive_canvas", title: "Печь",
    titleI18n: { ru: "Печь", en: "Furnace" }, size: "normal",
    width: panelWidth, height: panelHeight, summary: "", items: [], primitives,
    ...(supportsChrome ? {
      titleStyle: { x: 32, y: 22, width: panelWidth - 64, height: 50,
        fontSize: 36, color: "#FFFFFFFF", padding: 0,
        hidden: supportsFlexibleCanvas },
      closeStyle: { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
        width: 100, height: 100, fontSize: 56, color: "#FFFFFFFF", text: "×" },
    } as Pick<ServerUiWindowPayload, "titleStyle" | "closeStyle"> : {}),
  };
  return { ...base, windows: [...base.windows.filter(value => value.id !== furnaceWindowId), window] };
}
