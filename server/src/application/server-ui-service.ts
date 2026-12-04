import { performShopTransaction, ShopResult, ShopRuntime } from "./shop-service";
import { ShopListing, shopBuySeparatorsAfter } from "../shop-catalog";
import { DonationListing } from "../donation-catalog";
import { CentralGameServerAccountSnapshot } from "../central-account-client";
import { meteorShardTraderListing } from "../shop-catalog";
import { isInSpawnTraderZone } from "../anarchy-policy";
import { itemsById } from "../content-registry";
import { encodeItemComponents } from "../item-tag-codec";

export interface ServerUiRuntime extends ShopRuntime {
  uiRevision: number;
  accountSnapshot?: CentralGameServerAccountSnapshot;
  position?: { x: number; z: number };
  realMoneyPurchasesEnabled?: boolean;
  supportsPrimitiveUiV6?: boolean;
  selectedShopItemKey?: string;
  selectedSellItemKey?: string;
  inventoryCountForListing?: (listingId: string) => number;
}

export interface ServerUiFieldPayload {
  label: string;
  labelI18n?: LocalizedText;
  value: string;
  valueI18n?: LocalizedText;
  source: "" | "inventory_count";
}

export interface ServerUiActionPayload {
  id: string;
  text: string;
  textI18n?: LocalizedText;
  enabled: boolean;
  requiredItemCount: number;
  behavior: "server" | "platform_purchase";
  argument: string;
}

export interface ServerUiItemPayload {
  kind?: "item" | "empty";
  key: string;
  itemId: number;
  componentsNbt?: string;
  title: string;
  titleI18n?: LocalizedText;
  fields: ServerUiFieldPayload[];
  actions: ServerUiActionPayload[];
}

function buyItems(runtime: ServerUiRuntime, catalog: readonly ShopListing[]): ServerUiItemPayload[] {
  const listings = catalog.filter(value => value.buyCoins > 0 || value.buyRubies > 0);
  return listings.flatMap((listing, index) => [
    buyItem(runtime, listing),
    ...(index < listings.length - 1 && shopBuySeparatorsAfter.has(listing.id) ? [{
      kind: "empty" as const, key: `gap_after_${listing.id}`, itemId: 0, title: "", fields: [], actions: [],
    }] : []),
  ]);
}

export interface ServerUiWindowPayload {
  id: string;
  template: "catalog_details" | "primitive_canvas";
  title: string;
  titleI18n?: LocalizedText;
  size: "normal";
  width?: number;
  height?: number;
  summary: string;
  summaryI18n?: LocalizedText;
  items: ServerUiItemPayload[];
  primitives?: ServerUiPrimitivePayload[];
  modalPrimitives?: ServerUiPrimitivePayload[];
  frameColor?: string;
  frameAsset?: string;
  modalColor?: string;
  titleStyle?: ServerUiChromeStyle;
  closeStyle?: ServerUiChromeStyle;
  windowAnchor?: UiAnchor;
  windowX?: number;
  windowY?: number;
}

export interface ServerUiChromeStyle {
  anchor?: UiAnchor;
  pivot?: UiAnchor;
  x: number; y: number; width: number; height: number;
  fontSize: number;
  padding?: number;
  align?: "left" | "center" | "right";
  color?: string;
  backgroundColor?: string;
  fontStyle?: "normal" | "bold" | "italic";
  verticalAlign?: "top" | "middle" | "bottom";
  asset?: string;
  text?: string;
  hidden?: boolean;
  autoSize?: boolean;
  minFontSize?: number;
}

export type UiAnchor = "top_left" | "top_center" | "top_right" |
  "center_left" | "center" | "center_right" |
  "bottom_left" | "bottom_center" | "bottom_right";

export interface ServerUiPrimitivePayload {
  id: string;
  platformOnly?: "desktop" | "mobile";
  kind: "panel" | "text" | "button" | "input" | "group" | "scroll" | "list" | "grid" |
    "row" | "spacer" | "divider" | "section" | "image" | "filled_image" | "item_icon" | "item_slot" |
    "progress" | "compass" | "stat_icons" | "timer" | "distance" | "badge" | "tabs" |
    "toggle" | "slider" | "stepper" | "dropdown" | "notification" | "avatar";
  x: number; y: number; width: number; height: number;
  text: string;
  textI18n?: LocalizedText;
  parentId?: string;
  asset?: string;
  itemId?: number;
  componentsNbt?: string;
  count?: number;
  containerKind?: "player_inventory" | "player_equipment" | "chest" | "furnace";
  containerId?: number;
  slot?: number;
  value?: number;
  fillRate?: number;
  fillDirection?: "left_to_right" | "right_to_left" | "bottom_to_top" | "top_to_bottom";
  min?: number;
  max?: number;
  step?: number;
  columns?: number;
  spacing?: number;
  filterInputId?: string;
  sort?: "none" | "text_asc" | "text_desc";
  page?: number;
  pageSize?: number;
  options?: string[];
  optionsI18n?: { ru: string[]; en: string[] };
  selectedIndex?: number;
  targetX?: number;
  targetZ?: number;
  endsAt?: number;
  durationSeconds?: number;
  hidden?: boolean;
  pending?: boolean;
  required?: boolean;
  inputType?: "text" | "number";
  error?: string;
  tooltip?: string;
  color?: string;
  fontSize: number;
  autoSize?: boolean;
  minFontSize?: number;
  align?: "left" | "center" | "right";
  enabled?: boolean;
  behavior?: "navigate" | "server";
  targetWindowId?: string;
  actionId?: string;
  selection?: string;
  inputId?: string;
  maxLength?: number;
  changeActionId?: string;
  anchor?: UiAnchor;
  pivot?: UiAnchor;
  textColor?: string;
  backgroundColor?: string;
  fontStyle?: "normal" | "bold" | "italic";
  fontRole?: "body" | "emphasis" | "strong";
  verticalAlign?: "top" | "middle" | "bottom";
  padding?: number;
}

export interface PrimitiveUiPack {
  windows: ServerUiWindowPayload[];
  entryPoints: ServerUiEntryPointPayload[];
  hudWidgets?: ServerUiHudWidgetPayload[];
  builtInButtons?: ServerUiBuiltInButtonPayload[];
}

export interface ServerUiHotkeyHintPayload {
  text: string;
  platformOnly?: "desktop" | "mobile";
  textI18n?: LocalizedText;
  anchor: UiAnchor;
  pivot: UiAnchor;
  x: number;
  y: number;
  width: number;
  height: number;
  fontSize: number;
  minFontSize: number;
  autoSize: boolean;
  fontRole: "body" | "emphasis" | "strong";
  fontStyle: "normal" | "bold" | "italic";
  align: "left" | "center" | "right";
  textColor: string;
  borderColor: string;
  backgroundColor: string;
  borderWidth: number;
  padding: number;
}

export interface ServerUiBuiltInButtonPayload {
  id: "settings" | "crafting" | "shop.open" | "buyer.open" | "donation.open" | "shop.switch" | "buyer.switch";
  hotkeyHint: ServerUiHotkeyHintPayload;
}

function defaultHotkeyHint(text: string, rightCorner = false): ServerUiHotkeyHintPayload {
  return { text, anchor: rightCorner ? "top_right" : "bottom_left",
    pivot: "bottom_right",
    x: 0, y: 0, width: 52, height: 52,
    fontSize: 40, minFontSize: 12, autoSize: true, fontRole: "strong", fontStyle: "normal",
    align: "center", textColor: "#FFFFFFFF", borderColor: "#E2D5ABFF",
    backgroundColor: "#191B22FA", borderWidth: 3, padding: 2 };
}

/** A primitive canvas placed in a HUD lane, without window chrome or modal behavior. */
export interface ServerUiHudWidgetPayload {
  id: string;
  platformOnly?: "desktop" | "mobile";
  zone: string;
  order: number;
  priority: number;
  anchor?: UiAnchor;
  pivot?: UiAnchor;
  x?: number;
  y?: number;
  width: number;
  height: number;
  frameColor?: string;
  frameAsset?: string;
  primitives: ServerUiPrimitivePayload[];
}

export interface ServerUiStatePayload {
  uiRevision: number;
  coins: number;
  rootWindowId: string;
  openWindowId?: string;
  windows: ServerUiWindowPayload[];
  entryPoints: ServerUiEntryPointPayload[];
  builtInButtons: ServerUiBuiltInButtonPayload[];
  hudWidgets?: ServerUiHudWidgetPayload[];
}

export interface ServerUiEntryPointPayload {
  id: string;
  platformOnly?: "desktop" | "mobile";
  template: "hud_button";
  zone: "top_right_actions";
  order: number;
  priority: number;
  text: string;
  textI18n?: LocalizedText;
  icon: string;
  behavior: "navigate";
  targetWindowId: string;
  recommendedHotkey: string;
  hotkeyHint?: ServerUiHotkeyHintPayload;
  style?: ServerUiChromeStyle;
}

type RejectedUiAction = { kind: "rejected"; code: "invalid_state" | "rate_limited" | "conflict"; message: string };

type LocalizedText = { ru: string; en: string };
const t = (ru: string, en: string): LocalizedText => ({ ru, en });

function money(coins: number, rubies: number): string {
  return `${coins} мон.${rubies > 0 ? ` + ${rubies} руб.` : ""}`;
}

function moneyEn(coins: number, rubies: number): string {
  return `${coins} coins${rubies > 0 ? ` + ${rubies} rubies` : ""}`;
}

function commonFields(listing: ShopListing): ServerUiFieldPayload[] {
  return [
    { label: "Количество", labelI18n: t("Количество", "Quantity"), value: String(listing.count),
      valueI18n: t(String(listing.count), String(listing.count)), source: "" },
    { label: "В инвентаре", labelI18n: t("В инвентаре", "In inventory"), value: "",
      valueI18n: t("", ""), source: "inventory_count" },
  ];
}

function displayComponent(listing: ShopListing, key: string, limit: number): string | undefined {
  const tag = listing.components?.value[key];
  return tag?.type === "string" ? tag.value.slice(0, limit) : undefined;
}

function listingTitle(listing: ShopListing): string {
  const customName = displayComponent(listing, "game:custom_name", 80);
  return customName?.trim() ? customName.trim() : listing.title;
}

function listingTitleI18n(listing: ShopListing): LocalizedText {
  const customRu = displayComponent(listing, "game:custom_name", 80)?.trim();
  const customEn = displayComponent(listing, "game:custom_name_en", 80)?.trim();
  if (customRu || customEn) {
    // Keep custom NBT names intact if only one language was authored. If both
    // variants exist, send both so the client can select the active language.
    const fallback = customRu || customEn || listing.title;
    return t(customRu || fallback, customEn || fallback);
  }
  return t(listing.title, listing.titleEn ?? listing.title);
}

function descriptionFields(listing: ShopListing): ServerUiFieldPayload[] {
  const description = displayComponent(listing, "game:description", 512);
  if (description?.trim()) return [{ label: "Описание", labelI18n: t("Описание", "Description"),
    value: description, valueI18n: t(description,
      displayComponent(listing, "game:description_en", 512)?.trim() || description), source: "" }];
  const food = itemsById.get(listing.itemId)?.food;
  return food && food > 0 ? [{ label: "Описание", labelI18n: t("Описание", "Description"),
    value: `Восстанавливает ${food} ед. сытости`,
    valueI18n: t(`Восстанавливает ${food} ед. сытости`, `Restores ${food} hunger`), source: "" }] : [];
}

function buyItem(runtime: ServerUiRuntime, listing: ShopListing): ServerUiItemPayload {
  return {
    key: listing.id,
    itemId: listing.itemId,
    componentsNbt: encodeItemComponents(listing.components).toString("base64"),
    title: listingTitle(listing),
    titleI18n: listingTitleI18n(listing),
    fields: [
      ...descriptionFields(listing),
      { label: "Цена", labelI18n: t("Цена", "Price"), value: money(listing.buyCoins, listing.buyRubies),
        valueI18n: t(money(listing.buyCoins, listing.buyRubies), moneyEn(listing.buyCoins, listing.buyRubies)), source: "" },
      ...commonFields(listing),
    ],
    actions: [{
      id: "primary",
      text: "Купить",
      textI18n: t("Купить", "Buy"),
      enabled: (listing.buyCoins > 0 || listing.buyRubies > 0) &&
        runtime.coins >= listing.buyCoins && runtime.rubies >= listing.buyRubies,
      requiredItemCount: 0,
      behavior: "server",
      argument: "",
    }],
  };
}

function primitiveText(id: string, x: number, y: number, width: number, height: number,
  text: string, textI18n: LocalizedText, fontSize: number, extra: Partial<ServerUiPrimitivePayload> = {})
  : ServerUiPrimitivePayload {
  return { id, kind: "text", x, y, width, height, text, textI18n, fontSize, ...extra };
}

function primitiveShopBuyWindow(runtime: ServerUiRuntime, items: ServerUiItemPayload[]): ServerUiWindowPayload {
  const selectable = items.filter(item => item.kind !== "empty");
  const selected = selectable.find(item => item.key === runtime.selectedShopItemKey) ?? selectable[0];
  const primitives: ServerUiPrimitivePayload[] = [
    { id: "shop.grid.scroll", kind: "scroll", x: 42, y: 112, width: 525, height: 566,
      text: "", fontSize: 0, color: "#0000003D" },
    { id: "shop.grid", kind: "grid", parentId: "shop.grid.scroll", x: 0, y: 0, width: 502,
      height: 566, text: "", fontSize: 0, columns: 4, spacing: 10, padding: 10 },
    { id: "shop.balance.surface", kind: "image", x: 347, y: 42, width: 220, height: 54,
      text: "", fontSize: 0, asset: "button_pressed" },
    { id: "shop.balance.icon", kind: "image", x: 357, y: 49, width: 40, height: 40,
      text: "", fontSize: 0, asset: "gold_coin" },
    primitiveText("shop.balance", 405, 48, 152, 42, String(runtime.coins),
      t(String(runtime.coins), String(runtime.coins)), 40,
      { fontStyle: "bold", autoSize: true, minFontSize: 16 }),
    { id: "shop.details", kind: "image", x: 605, y: 112, width: 593, height: 566,
      text: "", fontSize: 0, asset: "window" },
  ];

  for (const item of selectable) {
    primitives.push({ id: `shop.offer.${item.key}`, kind: "button", parentId: "shop.grid",
      x: 0, y: 0, width: 118, height: 118, text: "", fontSize: 12, enabled: true,
      behavior: "server", actionId: `shop.select.${item.key}`, selection: item.key,
      asset: "button" });
    primitives.push({
      id: `shop.selected.surface.${item.key}`, kind: "image", parentId: `shop.offer.${item.key}`,
      x: 0, y: 0, width: 118, height: 118, text: "", fontSize: 0, asset: "button_pressed",
      hidden: item.key !== selected?.key,
    });
    primitives.push({ id: `shop.icon.${item.key}`, kind: "item_icon", parentId: `shop.offer.${item.key}`,
      x: 16, y: 16, width: 86, height: 86, text: "", fontSize: 0, itemId: item.itemId,
      ...(item.componentsNbt ? { componentsNbt: item.componentsNbt } : {}) });
  }

  if (selected) {
    primitives.push(
      { id: "shop.selected.header", kind: "image", x: 605, y: 42, width: 593, height: 187,
        text: "", fontSize: 0, asset: "button" },
      { id: "shop.selected.slot", kind: "image", x: 634, y: 88, width: 94, height: 94,
        text: "", fontSize: 0, asset: "slot" },
      { id: "shop.selected.icon", kind: "item_icon", x: 646, y: 100, width: 70, height: 70,
        text: "", fontSize: 0, itemId: selected.itemId,
        ...(selected.componentsNbt ? { componentsNbt: selected.componentsNbt } : {}) },
      primitiveText("shop.selected.title", 760, 76, 414, 119, selected.title, selected.titleI18n ??
        t(selected.title, selected.title), 30,
      { align: "center", fontStyle: "bold", autoSize: true, minFontSize: 18 }),
      { id: "shop.selected.fields.surface", kind: "image", x: 640, y: 264, width: 523,
        height: 270, text: "", fontSize: 0, asset: "button" },
    );

    const regularFields = selected.fields.filter(field => field.source !== "inventory_count");
    const fieldSlots = Math.max(...selectable.map(item =>
      item.fields.filter(field => field.source !== "inventory_count").length));
    const regularAreas = regularFields.reduce((sum, field) => sum + Math.max(1,
      Math.ceil(((field.label?.length ?? 0) + (field.value?.length ?? 0) + 2) / 36)), 0);
    const areaCount = Math.max(4, regularAreas) + 1;
    const fieldHeight = 222 / areaCount;
    const fontSize = Math.max(14, Math.min(32, fieldHeight * .7));
    let usedAreas = 0;
    for (let index = 0; index < regularFields.length; index++) {
      const field = regularFields[index];
      const areas = Math.max(1, Math.ceil(((field.label?.length ?? 0) + (field.value?.length ?? 0) + 2) / 36));
      const textRu = `${field.labelI18n?.ru ?? field.label}: ${field.valueI18n?.ru ?? field.value}`;
      const textEn = `${field.labelI18n?.en ?? field.label}: ${field.valueI18n?.en ?? field.value}`;
      const textValue = `${field.label}: ${field.value}`;
      const localized = t(textRu.slice(0, 160), textEn.slice(0, 160));
      primitives.push(primitiveText(`shop.field.${index}`, 664, 288 + usedAreas * fieldHeight,
        475, areas * fieldHeight, textValue.slice(0, 160), localized, fontSize,
        { align: "left", verticalAlign: "middle", autoSize: true, minFontSize: 14 }));
      usedAreas += areas;
    }
    for (let index = regularFields.length; index < fieldSlots; index++)
      primitives.push(primitiveText(`shop.field.${index}`, 664, 288, 475, 32,
        "", t("", ""), 14,
        { align: "left", verticalAlign: "middle", autoSize: true,
          minFontSize: 14, hidden: true }));
    const inventoryLabel = selected.fields.find(field => field.source === "inventory_count");
    const count = runtime.inventoryCountForListing?.(selected.key) ?? 0;
    primitives.push(primitiveText("shop.inventory.count", 664, 288 + (areaCount - 1) * fieldHeight,
      475, fieldHeight, `${inventoryLabel?.label ?? "В инвентаре"}: ${count}`,
      t(`${inventoryLabel?.labelI18n?.ru ?? inventoryLabel?.label ?? "В инвентаре"}: ${count}`,
        `${inventoryLabel?.labelI18n?.en ?? "In inventory"}: ${count}`), fontSize,
      { align: "left", verticalAlign: "middle", autoSize: true, minFontSize: 14 }));
    const action = selected.actions[0];
    if (action) primitives.push({ id: "shop.buy", kind: "button", x: 640, y: 569, width: 523,
      height: 74, text: action.text, textI18n: action.textI18n, fontSize: 28,
      autoSize: true, minFontSize: 14, fontStyle: "bold", enabled: action.enabled,
      behavior: "server", actionId: "shop.buy", selection: selected.key });
  }

  return {
    id: "shop.buy", template: "primitive_canvas", title: "Магазин",
    titleI18n: t("Магазин", "Shop"), size: "normal", width: 1240, height: 720,
    summary: "", summaryI18n: t("", ""), items: [], primitives,
    titleStyle: { x: 44, y: 34, width: 285, height: 42, fontSize: 34, fontStyle: "bold" },
    closeStyle: { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
      width: 100.8, height: 100.8, fontSize: 56, text: "×", autoSize: true, minFontSize: 12 },
  };
}

function sellItem(listing: ShopListing): ServerUiItemPayload {
  return {
    key: listing.id,
    itemId: listing.itemId,
    componentsNbt: encodeItemComponents(listing.components).toString("base64"),
    title: listingTitle(listing),
    titleI18n: listingTitleI18n(listing),
    fields: [
      ...descriptionFields(listing),
      { label: "Цена скупки", labelI18n: t("Цена скупки", "Sell price"),
        value: `${listing.sellCoins} мон.`,
        valueI18n: t(`${listing.sellCoins} мон.`, `${listing.sellCoins} coins`), source: "" },
      ...commonFields(listing),
    ],
    actions: [
      { id: "primary", text: "Продать 1", textI18n: t("Продать 1", "Sell 1"), enabled: true, requiredItemCount: listing.count,
        behavior: "server", argument: "" },
      { id: "secondary", text: "Продать 64", textI18n: t("Продать 64", "Sell 64"), enabled: true,
        requiredItemCount: listing.count * 64, behavior: "server", argument: "" },
      { id: "tertiary", text: "Продать всё", textI18n: t("Продать всё", "Sell all"), enabled: true,
        requiredItemCount: listing.count, behavior: "server", argument: "" },
    ],
  };
}

function primitiveShopSellWindow(runtime: ServerUiRuntime, items: ServerUiItemPayload[]): ServerUiWindowPayload {
  const selected = items.find(item => item.key === runtime.selectedSellItemKey) ?? items[0];
  const primitives: ServerUiPrimitivePayload[] = [
    { id: "buyer.grid.scroll", kind: "scroll", x: 42, y: 112, width: 525, height: 566,
      text: "", fontSize: 0, color: "#0000003D" },
    { id: "buyer.grid", kind: "grid", parentId: "buyer.grid.scroll", x: 0, y: 0, width: 502,
      height: 566, text: "", fontSize: 0, columns: 4, spacing: 10, padding: 10 },
    { id: "buyer.balance.surface", kind: "image", x: 347, y: 42, width: 220, height: 54,
      text: "", fontSize: 0, asset: "button_pressed" },
    { id: "buyer.balance.icon", kind: "image", x: 357, y: 49, width: 40, height: 40,
      text: "", fontSize: 0, asset: "gold_coin" },
    primitiveText("buyer.balance", 405, 48, 152, 42, String(runtime.coins),
      t(String(runtime.coins), String(runtime.coins)), 40,
      { fontStyle: "bold", autoSize: true, minFontSize: 16 }),
    { id: "buyer.details", kind: "image", x: 605, y: 112, width: 593, height: 566,
      text: "", fontSize: 0, asset: "window" },
  ];

  for (const item of items) {
    primitives.push({ id: `buyer.offer.${item.key}`, kind: "button", parentId: "buyer.grid",
      x: 0, y: 0, width: 118, height: 118, text: "", fontSize: 12, enabled: true,
      behavior: "server", actionId: `buyer.select.${item.key}`, selection: item.key,
      asset: "button" });
    primitives.push({
      id: `buyer.selected.surface.${item.key}`, kind: "image", parentId: `buyer.offer.${item.key}`,
      x: 0, y: 0, width: 118, height: 118, text: "", fontSize: 0, asset: "button_pressed",
      hidden: item.key !== selected?.key,
    });
    primitives.push({ id: `buyer.icon.${item.key}`, kind: "item_icon", parentId: `buyer.offer.${item.key}`,
      x: 16, y: 16, width: 86, height: 86, text: "", fontSize: 0, itemId: item.itemId,
      ...(item.componentsNbt ? { componentsNbt: item.componentsNbt } : {}) });
  }

  if (selected) {
    const count = runtime.inventoryCountForListing?.(selected.key) ?? 0;
    primitives.push(
      { id: "buyer.selected.header", kind: "image", x: 605, y: 42, width: 593, height: 187,
        text: "", fontSize: 0, asset: "button" },
      { id: "buyer.selected.slot", kind: "image", x: 634, y: 88, width: 94, height: 94,
        text: "", fontSize: 0, asset: "slot" },
      { id: "buyer.selected.icon", kind: "item_icon", x: 646, y: 100, width: 70, height: 70,
        text: "", fontSize: 0, itemId: selected.itemId,
        ...(selected.componentsNbt ? { componentsNbt: selected.componentsNbt } : {}) },
      primitiveText("buyer.selected.title", 760, 76, 414, 119, selected.title,
        selected.titleI18n ?? t(selected.title, selected.title), 30,
        { align: "center", fontStyle: "bold", autoSize: true, minFontSize: 18 }),
      { id: "buyer.selected.fields.surface", kind: "image", x: 640, y: 264, width: 523,
        height: 270, text: "", fontSize: 0, asset: "button" },
    );
    const regularFields = selected.fields.filter(field => field.source !== "inventory_count");
    const fieldSlots = Math.max(...items.map(item =>
      item.fields.filter(field => field.source !== "inventory_count").length));
    const regularAreas = regularFields.reduce((sum, field) => sum + Math.max(1,
      Math.ceil(((field.label?.length ?? 0) + (field.value?.length ?? 0) + 2) / 36)), 0);
    const areaCount = Math.max(4, regularAreas) + 1;
    const fieldHeight = 222 / areaCount;
    const fontSize = Math.max(14, Math.min(32, fieldHeight * .7));
    let usedAreas = 0;
    for (let index = 0; index < regularFields.length; index++) {
      const field = regularFields[index];
      const areas = Math.max(1, Math.ceil(((field.label?.length ?? 0) + (field.value?.length ?? 0) + 2) / 36));
      primitives.push(primitiveText(`buyer.field.${index}`, 664, 288 + usedAreas * fieldHeight,
        475, areas * fieldHeight, `${field.label}: ${field.value}`.slice(0, 160),
        t(`${field.labelI18n?.ru ?? field.label}: ${field.valueI18n?.ru ?? field.value}`.slice(0, 160),
          `${field.labelI18n?.en ?? field.label}: ${field.valueI18n?.en ?? field.value}`.slice(0, 160)),
        fontSize, { align: "left", verticalAlign: "middle", autoSize: true, minFontSize: 14 }));
      usedAreas += areas;
    }
    for (let index = regularFields.length; index < fieldSlots; index++)
      primitives.push(primitiveText(`buyer.field.${index}`, 664, 288, 475, 32,
        "", t("", ""), 14, { align: "left", verticalAlign: "middle", autoSize: true,
          minFontSize: 14, hidden: true }));
    const inventoryLabel = selected.fields.find(field => field.source === "inventory_count");
    primitives.push(primitiveText("buyer.inventory.count", 664, 288 + (areaCount - 1) * fieldHeight,
      475, fieldHeight, `${inventoryLabel?.label ?? "В инвентаре"}: ${count}`,
      t(`${inventoryLabel?.labelI18n?.ru ?? inventoryLabel?.label ?? "В инвентаре"}: ${count}`,
        `${inventoryLabel?.labelI18n?.en ?? "In inventory"}: ${count}`), fontSize,
      { align: "left", verticalAlign: "middle", autoSize: true, minFontSize: 14 }));

    const actionWidth = (523 - 2 * 12) / 3;
    const buttons = [
      { id: "buyer.sell.one", actionId: "buyer.sell_one", text: "Продать 1", en: "Sell 1", quantity: 1 },
      { id: "buyer.sell.stack", actionId: "buyer.sell_64", text: "Продать 64", en: "Sell 64", quantity: 64 },
      { id: "buyer.sell.all", actionId: "buyer.sell_all", text: "Продать всё", en: "Sell all", quantity: 0 },
    ];
    for (const [index, button] of buttons.entries()) primitives.push({ id: button.id,
      kind: "button", x: 640 + index * (actionWidth + 12),
      y: 569, width: actionWidth, height: 74, text: button.text, textI18n: t(button.text, button.en),
      fontSize: Math.min(28, actionWidth * .16), autoSize: true, minFontSize: 14, fontStyle: "bold",
      enabled: button.quantity === 0 ? count > 0 : count >= button.quantity,
      behavior: "server", actionId: button.actionId, selection: selected.key });
  }

  return {
    id: "shop.sell", template: "primitive_canvas", title: "Скупщик",
    titleI18n: t("Скупщик", "Buyer"), size: "normal", width: 1240, height: 720,
    summary: "", summaryI18n: t("", ""), items: [], primitives,
    titleStyle: { x: 44, y: 34, width: 285, height: 42, fontSize: 34, fontStyle: "bold" },
    closeStyle: { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
      width: 100.8, height: 100.8, fontSize: 56, text: "?", autoSize: true, minFontSize: 12 },
  };
}

function donationItem(listing: DonationListing): ServerUiItemPayload {
  return {
    key: listing.id,
    itemId: listing.itemId,
    title: listing.title,
    titleI18n: t(listing.title, listing.titleEn ?? listing.title),
    fields: [
      { label: "Описание", labelI18n: t("Описание", "Description"), value: listing.description,
        valueI18n: t(listing.description, listing.descriptionEn ?? listing.description), source: "" },
      { label: "Цена", labelI18n: t("Цена", "Price"), value: listing.priceLabel,
        valueI18n: t(listing.priceLabel, "Final price is shown in Yandex Games"), source: "" },
    ],
    actions: [{
      id: "primary",
      text: "Купить",
      textI18n: t("Купить", "Buy"),
      enabled: true,
      requiredItemCount: 0,
      behavior: "platform_purchase",
      argument: listing.providerProductId,
    }],
  };
}

function accountSnapshotItem(snapshot: CentralGameServerAccountSnapshot | undefined): ServerUiItemPayload {
  if (!snapshot) {
    return {
      key: "account.snapshot", itemId: 1805, title: "Аккаунт кластера",
      titleI18n: t("Аккаунт кластера", "Cluster account"),
      fields: [{ label: "Статус", labelI18n: t("Статус", "Status"),
        value: "Данные аккаунта временно недоступны",
        valueI18n: t("Данные аккаунта временно недоступны", "Account data is temporarily unavailable"), source: "" }],
      actions: [{ id: "refresh", text: "Обновить", textI18n: t("Обновить", "Refresh"),
        enabled: true, requiredItemCount: 0, behavior: "server", argument: "" }],
    };
  }
  const balances = snapshot.balances.length === 0 ? "Нет" : snapshot.balances.slice(0, 4)
    .map(value => `${value.currencyCode}: ${value.balance}`).join(" · ");
  const privileges = snapshot.entitlements.length === 0 ? "Нет" : snapshot.entitlements.slice(0, 4).join(" · ");
  return {
    key: "account.snapshot", itemId: 1805, title: "Аккаунт кластера",
    titleI18n: t("Аккаунт кластера", "Cluster account"),
    fields: [
      { label: "Донатный баланс", labelI18n: t("Донатный баланс", "Donation balance"),
        value: balances, valueI18n: t(balances, balances === "Нет" ? "None" : balances), source: "" },
      { label: "Привилегии", labelI18n: t("Привилегии", "Privileges"),
        value: privileges, valueI18n: t(privileges, privileges === "Нет" ? "None" : privileges), source: "" },
    ],
    actions: [{ id: "refresh", text: "Обновить", textI18n: t("Обновить", "Refresh"),
      enabled: true, requiredItemCount: 0, behavior: "server", argument: "" }],
  };
}

/** Builds a bounded, declarative presentation model. No domain command is exposed to the client. */
export function createServerUiState(runtime: ServerUiRuntime, catalog: readonly ShopListing[],
  donations: readonly DonationListing[] = [], primitivePack?: PrimitiveUiPack): ServerUiStatePayload {
  const summary = `Монеты: ${runtime.coins}`;
  const summaryI18n = t(summary, `Coins: ${runtime.coins}`);
  const buyCatalogItems = buyItems(runtime, catalog);
  const sellListings = catalog.filter(value => value.sellCoins > 0);
  if (runtime.position !== undefined && isInSpawnTraderZone(runtime.position))
    sellListings.push(meteorShardTraderListing);
  const sellCatalogItems = sellListings.map(sellItem);
  const shopBuyWindow = runtime.supportsPrimitiveUiV6
    ? primitiveShopBuyWindow(runtime, buyCatalogItems)
    : {
      id: "shop.buy", template: "catalog_details" as const, title: "Магазин",
      titleI18n: t("Магазин", "Shop"), size: "normal" as const, summary, summaryI18n,
      items: buyCatalogItems,
    };
  const entryPoints: ServerUiEntryPointPayload[] = [
    ...([[
      "shop.switch", "shop.buy", "Магазин",
    ], [
      "buyer.switch", "shop.sell", "Скупщик",
    ]] as const).flatMap(([id, targetWindowId, text]) => {
      const hint = primitivePack?.builtInButtons?.find(value => value.id === id)?.hotkeyHint;
      return hint ? [{ id: `${id}.hint`, template: "hud_button" as const,
        zone: "top_right_actions" as const, order: 0, priority: 0, text, icon: "",
        behavior: "navigate" as const, targetWindowId, recommendedHotkey: "",
        hotkeyHint: hint, style: { x: 0, y: 0, width: 1, height: 1, fontSize: 12, hidden: true } }] : [];
    }),
    { id: "shop.open", template: "hud_button", zone: "top_right_actions", order: 100, priority: 50,
      text: "Магазин", textI18n: t("Магазин", "Shop"), icon: "", behavior: "navigate",
      targetWindowId: "shop.buy", recommendedHotkey: "N" },
    { id: "buyer.open", template: "hud_button", zone: "top_right_actions", order: 110, priority: 50,
      text: "Скупщик", textI18n: t("Скупщик", "Buyer"), icon: "", behavior: "navigate",
      targetWindowId: "shop.sell", recommendedHotkey: "B" },
    ...(runtime.realMoneyPurchasesEnabled ? [{ id: "donation.open", template: "hud_button" as const,
      zone: "top_right_actions" as const, order: 120, priority: 50, text: "Донат",
      textI18n: t("Донат", "Donations"), icon: "", behavior: "navigate" as const,
      targetWindowId: "commerce.donate", recommendedHotkey: "" }] : []),
    ...(primitivePack?.entryPoints ?? []),
  ];
  const builtInButtonDefaults: ServerUiBuiltInButtonPayload[] = [
    { id: "settings", hotkeyHint: defaultHotkeyHint("Tab") },
    { id: "crafting", hotkeyHint: defaultHotkeyHint("E", true) },
  ];
  return {
    uiRevision: runtime.uiRevision,
    coins: runtime.coins,
    rootWindowId: "",
    entryPoints: entryPoints.map(entry => {
      const hint = primitivePack?.builtInButtons?.find(value => value.id === entry.id)?.hotkeyHint ??
        entry.hotkeyHint ?? (entry.recommendedHotkey ? defaultHotkeyHint(entry.recommendedHotkey) : undefined);
      return { ...entry, ...(hint ? { hotkeyHint: hint } : {}) };
    }),
    builtInButtons: builtInButtonDefaults.map(button =>
      primitivePack?.builtInButtons?.find(value => value.id === button.id) ?? button),
    hudWidgets: primitivePack?.hudWidgets ?? [],
    windows: [
      shopBuyWindow,
      {
        id: "shop.sell", template: runtime.supportsPrimitiveUiV6 ? "primitive_canvas" : "catalog_details",
        title: "Скупщик", titleI18n: t("Скупщик", "Buyer"),
        size: "normal", summary, summaryI18n,
        items: runtime.supportsPrimitiveUiV6 ? [] : sellCatalogItems,
        ...(runtime.supportsPrimitiveUiV6 ? primitiveShopSellWindow(runtime, sellCatalogItems) : {}),
      },
      ...(runtime.realMoneyPurchasesEnabled ? [{
        id: "commerce.donate", template: "catalog_details", title: "Донат-магазин",
        titleI18n: t("Донат-магазин", "Donation Shop"), size: "normal",
        summary: runtime.accountSnapshot
          ? `Покупки подтверждаются сервером · ревизия аккаунта ${runtime.accountSnapshot.revision}`
          : "Покупки подтверждаются сервером · аккаунт временно недоступен",
        summaryI18n: runtime.accountSnapshot
          ? t(`Покупки подтверждаются сервером · ревизия аккаунта ${runtime.accountSnapshot.revision}`,
            `Purchases are confirmed by the server · account revision ${runtime.accountSnapshot.revision}`)
          : t("Покупки подтверждаются сервером · аккаунт временно недоступен",
            "Purchases are confirmed by the server · account temporarily unavailable"),
        items: [accountSnapshotItem(runtime.accountSnapshot), ...donations.map(donationItem)],
      } as ServerUiWindowPayload] : []),
      ...(primitivePack?.windows ?? []),
    ],
  };
}

/** Resolves an opaque UI action through the server-owned window/action allow-list. */
export function performServerUiAction(runtime: ServerUiRuntime, payload: unknown, now: number,
  listings: ReadonlyMap<string, ShopListing>): ShopResult | RejectedUiAction {
  const request = (payload ?? {}) as {
    windowId?: unknown; revision?: unknown; actionId?: unknown; selection?: unknown;
  };
  if (request.revision !== runtime.uiRevision || typeof request.windowId !== "string" ||
      typeof request.actionId !== "string" || typeof request.selection !== "string" ||
      request.windowId.length > 80 || request.actionId.length > 80 || request.selection.length > 80)
    return { kind: "rejected", code: "invalid_state", message: "Invalid or stale UI action" };

  let mode: "buy" | "sell";
  let quantity: number;
  if (request.windowId === "shop.buy" && request.actionId === "primary") {
    mode = "buy";
    quantity = 1;
  } else if (request.windowId === "shop.sell") {
    mode = "sell";
    if (request.actionId === "primary") quantity = 1;
    else if (request.actionId === "secondary") quantity = 64;
    else if (request.actionId === "tertiary") quantity = 0;
    else return { kind: "rejected", code: "invalid_state", message: "UI action is not allowed" };
  } else {
    return { kind: "rejected", code: "invalid_state", message: "UI action is not allowed" };
  }
  const meteorSale = request.selection === meteorShardTraderListing.id;
  if (meteorSale && (runtime.position === undefined || !isInSpawnTraderZone(runtime.position)))
    return { kind: "rejected", code: "invalid_state", message: "Meteor Shards can only be sold at Spawn" };
  return performShopTransaction(runtime, { listingId: request.selection, mode, quantity }, now, listings,
    meteorSale);
}
