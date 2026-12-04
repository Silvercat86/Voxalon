import type { PrimitiveUiPack, ServerUiPrimitivePayload, ServerUiWindowPayload } from "./server-ui-service";

export const chestWindowId = "server.chest";

/** The slot positions and their container addresses are supplied by the server. */
export function chestUiPack(base: PrimitiveUiPack, containerId: number, chestSlots: number,
  supportsChrome = false, supportsFlexibleCanvas = false): PrimitiveUiPack {
  const slots: ServerUiPrimitivePayload[] = [];
  const slotSize = supportsFlexibleCanvas ? 140 : 96;
  const gap = 4;
  const panelWidth = supportsFlexibleCanvas ? 1820 : 1240;
  const panelHeight = supportsFlexibleCanvas ? 720 : 550;
  const sectionWidth = 6 * slotSize + 5 * gap;
  const sideGap = supportsFlexibleCanvas ? 36 : (panelWidth - 2 * sectionWidth) / 3;
  const columnGap = supportsFlexibleCanvas ? 28 : sideGap;
  const inventoryX = sideGap;
  const chestX = inventoryX + sectionWidth + columnGap;
  const contentTop = supportsChrome ? 100 : 132;
  const hotbarTop = contentTop + 3 * slotSize + 2 * gap + 12;
  const slot = (id: string, kind: "player_inventory" | "chest", address: number,
    index: number, x: number, y: number): ServerUiPrimitivePayload => ({
    id, kind: "item_slot", x, y, width: slotSize, height: slotSize,
    text: "", fontSize: supportsFlexibleCanvas ? 32 : 20,
    containerKind: kind, containerId: address, slot: index,
  });
  for (let index = 0; index < 18; index++)
    slots.push(slot(`inventory.${index}`, "player_inventory", 0, index + 6,
      inventoryX + (index % 6) * (slotSize + gap), contentTop + Math.floor(index / 6) * (slotSize + gap)));
  for (let index = 0; index < 6; index++)
    slots.push(slot(`hotbar.${index}`, "player_inventory", 0, index,
      inventoryX + index * (slotSize + gap), hotbarTop));
  for (let index = 0; index < chestSlots; index++)
    slots.push(slot(`chest.${index}`, "chest", containerId, index,
      chestX + (index % 6) * (slotSize + gap), contentTop + Math.floor(index / 6) * (slotSize + gap)));
  const label = (id: string, ru: string, en: string, x: number): ServerUiPrimitivePayload => ({
    id, kind: "text", x, y: supportsChrome ? 34 : 82,
    width: sectionWidth, height: 52, text: ru,
    textI18n: { ru, en }, fontSize: 34, align: "center",
  });
  const primitives = [
    label("inventory.title", "Инвентарь", "Inventory", inventoryX),
    label("chest.title", "Сундук", "Chest", chestX),
    ...slots,
  ] as ServerUiPrimitivePayload[];
  const window: ServerUiWindowPayload = {
    id: chestWindowId, template: "primitive_canvas", title: "Сундук",
    titleI18n: { ru: "Сундук", en: "Chest" }, size: "normal",
    width: panelWidth, height: panelHeight, summary: "", items: [], primitives,
    ...(supportsChrome ? {
      titleStyle: { x: 32, y: 22, width: panelWidth - 64, height: 50,
        fontSize: 36, color: "#FFFFFFFF", padding: 0, hidden: true },
      closeStyle: { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
        width: 100, height: 100, fontSize: 56, color: "#FFFFFFFF", text: "×" },
    } as Pick<ServerUiWindowPayload, "titleStyle" | "closeStyle"> : {}),
  };
  return { ...base, windows: [...base.windows.filter(value => value.id !== chestWindowId), window] };
}
