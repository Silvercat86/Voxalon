import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import type { PrimitiveUiPack, ServerUiEntryPointPayload, ServerUiHudWidgetPayload, ServerUiPrimitivePayload,
  ServerUiWindowPayload } from "./server-ui-service";

const emptyPack = (): PrimitiveUiPack => ({ windows: [], entryPoints: [], hudWidgets: [] });
const identifier = /^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,79}$/;
const color = /^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$/;
const reservedWindow = /^(shop\.|commerce\.|spawn\.|server\.(chest|furnace)$)/;
const knownWindowIds = new Set(["shop.buy", "shop.sell", "commerce.donate"]);
const builtInEntryIds = new Set(["shop.open", "buyer.open", "donation.open"]);
const primitiveKinds = new Set(["panel", "text", "button", "input", "group", "scroll", "list", "grid",
  "row", "spacer", "divider", "section", "image", "filled_image", "item_icon", "item_slot", "progress", "compass",
  "stat_icons", "timer", "distance", "badge", "tabs", "toggle", "slider", "stepper", "dropdown",
  "notification", "avatar"]);
const parentKinds = new Set(["group", "scroll", "list", "grid", "row", "section", "panel", "button"]);
const actionKinds = new Set(["button", "tabs", "toggle", "slider", "stepper", "dropdown"]);
const assets = new Set([
  "window", "slot", "button", "button_pressed", "selection", "toolbelt", "inventory_panel",
  "gold_coin", "meteor_arrow", "furnace_fire", "furnace_arrow",
  "heart", "heart_empty", "heart_full", "heart_half",
  "armor", "armor_empty", "armor_full", "armor_half",
  "hunger", "hunger_empty", "hunger_full",
  "empty_armor_slot_helmet", "empty_armor_slot_chestplate",
  "empty_armor_slot_leggings", "empty_armor_slot_boots",
  "voxalon_logo", "main_menu_background",
  "mobile_attack", "mobile_place", "mobile_jump", "mobile_joystick",
]);
const containerKinds = new Set(["player_inventory", "player_equipment", "chest", "furnace"]);
const legacyKinds = new Set(["panel", "text", "button", "input"]);
const v3Assets = new Set(["gold_coin", "meteor_arrow", "slot", "heart", "armor", "hunger", "button", "window"]);
const v3Fields = ["parentId", "asset", "itemId", "count", "containerKind", "containerId", "slot",
  "value", "min", "max", "step", "columns", "spacing", "filterInputId", "sort", "page",
  "pageSize", "options", "optionsI18n", "selectedIndex", "targetX", "targetZ", "endsAt", "durationSeconds",
  "hidden", "pending", "required", "inputType", "error", "tooltip"] as const;
const anchors = new Set(["top_left", "top_center", "top_right", "center_left", "center",
  "center_right", "bottom_left", "bottom_center", "bottom_right"]);
const platforms = new Set(["desktop", "mobile"]);
const hudZones = new Set(["bottom_left_feed", "top_right_actions", "hotbar_left", "hotbar_right",
  "hotbar_status", "top_center_events", "center_notifications", "screen"]);
const v5Fields = ["anchor", "pivot", "textColor", "backgroundColor", "fontStyle",
  "verticalAlign", "padding"] as const;
const v6Fields = ["componentsNbt", "autoSize", "minFontSize"] as const;
const v8Fields = ["fillRate", "fillDirection", "fontRole"] as const;
const legacyCanvasWidth = 1240;
const legacyCanvasHeight = 720;

/** Keep new pack windows away from already released clients. */
export function compatiblePrimitiveUiPack(pack: PrimitiveUiPack, version: 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8): PrimitiveUiPack {
  if (version === 8) return pack;
  const windows = pack.windows.filter(window => {
    if (version < 8 && [...window.primitives ?? [], ...window.modalPrimitives ?? []].some(element =>
      element.kind === "filled_image" || v8Fields.some(key => element[key] !== undefined))) return false;
    if (version === 7) return true;
    if (!legacyLayoutCompatible(window)) return false;
    if (version < 6 && ([window.titleStyle, window.closeStyle].some(style => style &&
        v6Fields.some(key => (style as unknown as Record<string, unknown>)[key] !== undefined)) ||
        [...window.primitives ?? [], ...window.modalPrimitives ?? []].some(element =>
          v6Fields.some(key => element[key] !== undefined)))) return false;
    if (version < 5 && (window.frameColor !== undefined || window.frameAsset !== undefined ||
        window.modalColor !== undefined || window.titleStyle !== undefined ||
        window.closeStyle !== undefined || window.windowAnchor !== undefined ||
        window.windowX !== undefined || window.windowY !== undefined ||
        [...window.primitives ?? [], ...window.modalPrimitives ?? []].some(element =>
          v5Fields.some(key => element[key] !== undefined)))) return false;
    if (version === 6 || version === 5 || version === 4) return true;
    if (version < 4 && (window.width !== undefined || window.height !== undefined)) return false;
    if (version === 1 && (window.modalPrimitives?.length ?? 0) > 0) return false;
    return [...window.primitives ?? [], ...window.modalPrimitives ?? []].every(element =>
      version === 3
        ? (element.asset === undefined || v3Assets.has(element.asset))
        : legacyKinds.has(element.kind) && v3Fields.every(key => element[key] === undefined) &&
          (version === 2 || element.changeActionId === undefined));
  });
  const ids = new Set(windows.map(window => window.id));
  return { windows, hudWidgets: [], builtInButtons: pack.builtInButtons, entryPoints: pack.entryPoints.filter(entry =>
    ids.has(entry.targetWindowId) && (version >= 5 || entry.style === undefined) &&
    (version >= 6 || !entry.style ||
      !v6Fields.some(key => (entry.style as unknown as Record<string, unknown>)[key] !== undefined))) };
}

function legacyLayoutCompatible(window: ServerUiWindowPayload): boolean {
  const width = window.width ?? legacyCanvasWidth;
  const height = window.height ?? legacyCanvasHeight;
  if (width < 320 || width > legacyCanvasWidth || height < 320 || height > legacyCanvasHeight ||
      Math.abs(window.windowX ?? 0) > legacyCanvasWidth ||
      Math.abs(window.windowY ?? 0) > legacyCanvasHeight) return false;
  if ([window.titleStyle, window.closeStyle].some(style => style &&
      (Math.abs(style.x) > legacyCanvasWidth || Math.abs(style.y) > legacyCanvasHeight ||
       style.width > legacyCanvasWidth || style.height > legacyCanvasHeight))) return false;
  return [...window.primitives ?? [], ...window.modalPrimitives ?? []].every(element =>
    element.width <= legacyCanvasWidth && element.height <= legacyCanvasHeight &&
    (element.anchor === undefined
      ? element.x + element.width <= legacyCanvasWidth &&
        element.y + element.height <= legacyCanvasHeight
      : Math.abs(element.x) <= legacyCanvasWidth && Math.abs(element.y) <= legacyCanvasHeight));
}

function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}
function id(value: unknown): value is string { return typeof value === "string" && identifier.test(value); }
function text(value: unknown, max: number): value is string {
  return typeof value === "string" && value.length <= max;
}
function localized(value: unknown, max: number): boolean {
  return value === undefined || (record(value) && text(value.ru, max) && text(value.en, max));
}
function bounded(value: unknown, min: number, max: number): value is number {
  return typeof value === "number" && Number.isFinite(value) && value >= min && value <= max;
}
function layoutNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(Math.fround(value));
}
function optionalColor(value: unknown): boolean {
  return value === undefined || (typeof value === "string" && color.test(value));
}
function optionalBase64(value: unknown, maxLength: number): boolean {
  return value === undefined || (typeof value === "string" && value.length <= maxLength &&
    value.length % 4 === 0 && /^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/.test(value));
}
function optionalAnchor(value: unknown): boolean {
  return value === undefined || anchors.has(String(value));
}
function chromeStyle(value: unknown): boolean {
  return value === undefined || (record(value) && optionalAnchor(value.anchor) &&
    optionalAnchor(value.pivot) && layoutNumber(value.x) && layoutNumber(value.y) &&
    layoutNumber(value.width) && value.width > 0 &&
    layoutNumber(value.height) && value.height > 0 && bounded(value.fontSize, 12, 96) &&
    (value.padding === undefined || bounded(value.padding, 0, 100)) &&
    (value.align === undefined || ["left", "center", "right"].includes(String(value.align))) &&
    optionalColor(value.color) && optionalColor(value.backgroundColor) &&
    (value.fontStyle === undefined || ["normal", "bold", "italic"].includes(String(value.fontStyle))) &&
    (value.verticalAlign === undefined || ["top", "middle", "bottom"].includes(String(value.verticalAlign))) &&
    (value.asset === undefined || assets.has(String(value.asset))) &&
    (value.text === undefined || text(value.text, 40)) &&
    (value.hidden === undefined || typeof value.hidden === "boolean") &&
    (value.autoSize === undefined || typeof value.autoSize === "boolean") &&
    (value.minFontSize === undefined || (value.autoSize === true &&
      bounded(value.minFontSize, 12, value.fontSize))));
}
function hotkeyHint(value: unknown): boolean {
  return record(value) && text(value.text, 24) && localized(value.textI18n, 24) &&
    (value.platformOnly === undefined || platforms.has(String(value.platformOnly))) &&
    anchors.has(String(value.anchor)) && anchors.has(String(value.pivot)) &&
    bounded(value.x, -4096, 4096) && bounded(value.y, -4096, 4096) &&
    bounded(value.width, 1, 512) && bounded(value.height, 1, 512) &&
    bounded(value.fontSize, 12, 96) && bounded(value.minFontSize, 0, value.fontSize as number) &&
    typeof value.autoSize === "boolean" &&
    ["body", "emphasis", "strong"].includes(String(value.fontRole)) &&
    ["normal", "bold", "italic"].includes(String(value.fontStyle)) &&
    ["left", "center", "right"].includes(String(value.align)) &&
    [value.textColor, value.borderColor, value.backgroundColor].every(colorValue =>
      typeof colorValue === "string" && color.test(colorValue)) &&
    bounded(value.borderWidth, 0, 32) && bounded(value.padding, 0, 32);
}
function fail(reason: string): never { throw new Error(`Invalid primitive UI pack: ${reason}`); }

export function validatePrimitiveUiPack(raw: unknown): PrimitiveUiPack {
  if (!record(raw) || raw.format !== 1 || !Array.isArray(raw.windows) || !Array.isArray(raw.entryPoints))
    fail("header");
  const windows = raw.windows as unknown[];
  const entryPoints = raw.entryPoints as unknown[];
  const windowIds = new Set<string>();
  for (const source of windows) {
    if (!record(source) || !id(source.id) || reservedWindow.test(source.id) ||
        windowIds.has(source.id) || source.template !== "primitive_canvas" || source.size !== "normal" ||
        ((source.width !== undefined || source.height !== undefined) &&
          (!layoutNumber(source.width) || source.width <= 0 ||
           !layoutNumber(source.height) || source.height <= 0)) ||
        !text(source.title, 80) || !localized(source.titleI18n, 80) ||
        !text(source.summary, 160) || !localized(source.summaryI18n, 160) ||
        !optionalColor(source.frameColor) || !optionalColor(source.modalColor) ||
        (source.frameAsset !== undefined && !assets.has(String(source.frameAsset))) ||
        !chromeStyle(source.titleStyle) || !chromeStyle(source.closeStyle) ||
        !optionalAnchor(source.windowAnchor) ||
        (source.windowX !== undefined && !layoutNumber(source.windowX)) ||
        (source.windowY !== undefined && !layoutNumber(source.windowY)) ||
        !Array.isArray(source.items) || source.items.length !== 0 ||
        !Array.isArray(source.primitives) || source.primitives.length > 128 ||
        (source.modalPrimitives !== undefined && (!Array.isArray(source.modalPrimitives) || source.modalPrimitives.length > 64)))
      fail("window");
    windowIds.add(source.id);
    const primitiveIds = new Set<string>();
    const actionIds = new Set<string>();
    const actionKindsById = new Map<string, string>();
    const buttonSelectionsByAction = new Map<string, Set<string>>();
    const primitives = [...source.primitives as unknown[], ...(source.modalPrimitives as unknown[] | undefined ?? [])];
    for (const element of primitives) {
      if (!record(element) || !id(element.id) || primitiveIds.has(element.id) ||
          !primitiveKinds.has(String(element.kind)) ||
          !layoutNumber(element.x) || (element.anchor === undefined && element.x < 0) ||
          !layoutNumber(element.y) || (element.anchor === undefined && element.y < 0) ||
          !layoutNumber(element.width) || element.width <= 0 ||
          !layoutNumber(element.height) || element.height <= 0 ||
          (element.anchor === undefined && ((element.x as number) + (element.width as number) >
            (source.width ?? 1240) || (element.y as number) + (element.height as number) >
            (source.height ?? 720))) ||
          !text(element.text, 160) || !localized(element.textI18n, 160) ||
          !optionalColor(element.color) || !optionalColor(element.textColor) ||
          !optionalColor(element.backgroundColor) || !optionalAnchor(element.anchor) ||
          (element.platformOnly !== undefined && !platforms.has(String(element.platformOnly))) ||
          !optionalBase64(element.componentsNbt, 131072) ||
          (element.autoSize !== undefined && typeof element.autoSize !== "boolean") ||
          (element.minFontSize !== undefined && (!bounded(element.minFontSize, 12,
            typeof element.fontSize === "number" ? element.fontSize : 0) || element.autoSize !== true)) ||
          (element.autoSize === true && !["text", "button", "input", "section", "timer", "distance",
            "badge", "tabs", "toggle", "slider", "stepper", "dropdown", "notification", "avatar"]
            .includes(String(element.kind))) ||
          !optionalAnchor(element.pivot) ||
          (element.fillDirection !== undefined && !["left_to_right", "right_to_left",
            "bottom_to_top", "top_to_bottom"].includes(String(element.fillDirection))) ||
          (element.fontStyle !== undefined && !["normal", "bold", "italic"].includes(String(element.fontStyle))) ||
          (element.fontRole !== undefined && !["body", "emphasis", "strong"].includes(String(element.fontRole))) ||
          (element.verticalAlign !== undefined && !["top", "middle", "bottom"].includes(String(element.verticalAlign))) ||
          (element.padding !== undefined && !bounded(element.padding, 0, 100)) ||
          (element.align !== undefined && !["left", "center", "right"].includes(String(element.align))) ||
          !bounded(element.fontSize, ["text", "button", "input", "section", "timer", "distance", "badge",
            "tabs", "toggle", "slider", "stepper", "dropdown", "notification", "avatar"].includes(String(element.kind)) ? 12 : 0, 48))
        fail("primitive");
      primitiveIds.add(element.id);
      if ((element.parentId !== undefined && !id(element.parentId)) ||
          (element.asset !== undefined && !assets.has(String(element.asset))) ||
          (element.itemId !== undefined && (!Number.isInteger(element.itemId) || !bounded(element.itemId, 0, 65535))) ||
          (element.count !== undefined && (!Number.isInteger(element.count) || !bounded(element.count, 0, 65535))) ||
          (element.containerKind !== undefined && !containerKinds.has(String(element.containerKind))) ||
          (element.containerId !== undefined && (!Number.isInteger(element.containerId) || !bounded(element.containerId, 0, 0xffffffff))) ||
          (element.slot !== undefined && (!Number.isInteger(element.slot) || !bounded(element.slot, 0, 255))) ||
          (element.columns !== undefined && (!Number.isInteger(element.columns) || !bounded(element.columns, 1, 16))) ||
          (element.spacing !== undefined && !bounded(element.spacing, 0, 64)) ||
          (element.filterInputId !== undefined && !id(element.filterInputId)) ||
          (element.sort !== undefined && !["none", "text_asc", "text_desc"].includes(String(element.sort))) ||
          (element.page !== undefined && (!Number.isInteger(element.page) || !bounded(element.page, 0, 10000))) ||
          (element.pageSize !== undefined && (!Number.isInteger(element.pageSize) || !bounded(element.pageSize, 1, 128))) ||
          (element.hidden !== undefined && typeof element.hidden !== "boolean") ||
          (element.pending !== undefined && typeof element.pending !== "boolean") ||
          (element.required !== undefined && typeof element.required !== "boolean") ||
          (element.inputType !== undefined && !["text", "number"].includes(String(element.inputType))) ||
          (element.error !== undefined && !text(element.error, 160)) ||
          (element.tooltip !== undefined && !text(element.tooltip, 512)) ||
          (element.options !== undefined && (!Array.isArray(element.options) || element.options.length > 16 ||
            element.options.some(option => !text(option, 80)))) ||
          (element.optionsI18n !== undefined && (!record(element.optionsI18n) ||
            !Array.isArray(element.optionsI18n.ru) || !Array.isArray(element.optionsI18n.en) ||
            element.optionsI18n.ru.length !== (element.options as unknown[] | undefined)?.length ||
            element.optionsI18n.en.length !== (element.options as unknown[] | undefined)?.length ||
            element.optionsI18n.ru.some(option => !text(option, 80)) ||
            element.optionsI18n.en.some(option => !text(option, 80)))) ||
          (element.selectedIndex !== undefined && (!Number.isInteger(element.selectedIndex) ||
            !bounded(element.selectedIndex, 0, 15))) ||
          (element.value !== undefined && !bounded(element.value, -1000000, 1000000)) ||
          (element.fillRate !== undefined && !bounded(element.fillRate, -1000000, 1000000)) ||
          (element.min !== undefined && !bounded(element.min, -1000000, 1000000)) ||
          (element.max !== undefined && !bounded(element.max, -1000000, 1000000)) ||
          (element.step !== undefined && !bounded(element.step, 0.001, 1000000)) ||
          (element.targetX !== undefined && !bounded(element.targetX, -30000000, 30000000)) ||
          (element.targetZ !== undefined && !bounded(element.targetZ, -30000000, 30000000)) ||
          (element.endsAt !== undefined && !bounded(element.endsAt, 0, 10000000000000)) ||
          (element.durationSeconds !== undefined && !bounded(element.durationSeconds, 0, 3600))) fail("properties");
      if ((element.kind === "item_icon" || element.kind === "item_slot") &&
          (!element.containerKind && (!Number.isInteger(element.itemId) || element.itemId === 0)))
        fail("item source");
      if (element.componentsNbt !== undefined &&
          (!['item_icon', 'item_slot'].includes(String(element.kind)) || element.containerKind !== undefined))
        fail("item components");
      if (element.kind === "compass" && (element.targetX === undefined || element.targetZ === undefined))
        fail("compass target");
      if (element.kind === "timer" && element.endsAt === undefined) fail("timer deadline");
      if (["image", "filled_image", "stat_icons"].includes(String(element.kind)) && element.asset === undefined)
        fail("image asset");
      if (element.kind === "filled_image" && element.fillDirection === undefined)
        fail("fill direction");
      if (element.kind === "toggle" && element.value !== 0 && element.value !== 1) fail("toggle value");
      if (element.kind === "stat_icons" && (element.max as number) - (element.min as number) > 20)
        fail("icon count");
      if (["slider", "progress", "stepper", "stat_icons", "filled_image"].includes(String(element.kind)) &&
          (!bounded(element.min, -1000000, 1000000) || !bounded(element.max, -1000000, 1000000) ||
           (element.max as number) <= (element.min as number) ||
           !bounded(element.value, element.min as number, element.max as number))) fail("range");
      if (["slider", "stepper"].includes(String(element.kind)) &&
          !bounded(element.step, 0.001, 1000000)) fail("step");
      if (["tabs", "dropdown"].includes(String(element.kind)) &&
          (!Array.isArray(element.options) || element.options.length === 0 ||
           !Number.isInteger(element.selectedIndex) ||
           (element.selectedIndex as number) < 0 || (element.selectedIndex as number) >= element.options.length))
        fail("options");
      if (element.kind === "input" && (!bounded(element.maxLength, 1, 80) ||
          !Number.isInteger(element.maxLength) ||
          (element.changeActionId !== undefined && !id(element.changeActionId)))) fail("input length");
      if (element.kind === "input" && element.changeActionId !== undefined) {
        if (actionIds.has(element.changeActionId as string)) fail("duplicate action");
        actionIds.add(element.changeActionId as string);
        actionKindsById.set(element.changeActionId as string, "input");
      }
      if (actionKinds.has(String(element.kind))) {
        if (typeof element.enabled !== "boolean" ||
            (element.behavior !== "navigate" && element.behavior !== "server") ||
            (element.behavior === "navigate" && !id(element.targetWindowId)) ||
            (element.behavior === "server" && !id(element.actionId)) ||
            (element.selection !== undefined && !text(element.selection, 80)) ||
            (element.inputId !== undefined && !id(element.inputId))) fail("button");
        if (element.behavior === "server") {
          const actionId = element.actionId as string;
          if (actionIds.has(actionId)) {
            if (element.kind !== "button" || actionKindsById.get(actionId) !== "button")
              fail("duplicate action");
            const selections = buttonSelectionsByAction.get(actionId)!;
            const selection = String(element.selection ?? "");
            if (selections.has(selection)) fail("duplicate action");
            selections.add(selection);
          } else {
            actionIds.add(actionId);
            actionKindsById.set(actionId, String(element.kind));
            if (element.kind === "button")
              buttonSelectionsByAction.set(actionId, new Set([String(element.selection ?? "")]));
          }
        }
      }
    }
    for (const element of primitives) {
      const button = element as ServerUiPrimitivePayload;
      if (actionKinds.has(button.kind) && button.inputId &&
          !primitives.some(candidate => record(candidate) && candidate.id === button.inputId && candidate.kind === "input"))
        fail("button input target");
      if (button.filterInputId && (!["list", "grid"].includes(button.kind) ||
          !primitives.some(candidate => record(candidate) && candidate.id === button.filterInputId &&
            candidate.kind === "input"))) fail("list filter");
    }
    for (const layer of [source.primitives as ServerUiPrimitivePayload[],
      (source.modalPrimitives as ServerUiPrimitivePayload[] | undefined) ?? []]) {
      const byId = new Map(layer.map(element => [element.id, element]));
      for (const element of layer) {
        if (element.filterInputId && byId.get(element.filterInputId)?.kind !== "input")
          fail("list filter layer");
        if (!element.parentId) continue;
        let parentId: string | undefined = element.parentId;
        const ancestors = new Set([element.id]);
        while (parentId) {
          if (ancestors.has(parentId)) fail("parent cycle");
          ancestors.add(parentId);
          const parent = byId.get(parentId);
          if (!parent || !parentKinds.has(parent.kind)) fail("parent");
          if (element.parentId === parentId && element.anchor === undefined &&
              (element.x + element.width > parent.width || element.y + element.height > parent.height))
            fail("child bounds");
          parentId = parent.parentId;
        }
      }
    }
  }
  for (const source of windows) {
    const window = source as ServerUiWindowPayload;
    for (const element of [...window.primitives ?? [], ...window.modalPrimitives ?? []])
      if (actionKinds.has(element.kind) && element.behavior === "navigate" &&
          !windowIds.has(element.targetWindowId!) && !knownWindowIds.has(element.targetWindowId!))
        fail("navigation target");
  }
  const entryIds = new Set<string>();
  for (const source of entryPoints) {
    if (!record(source) || !id(source.id) || entryIds.has(source.id) || builtInEntryIds.has(source.id) ||
        source.template !== "hud_button" || source.zone !== "top_right_actions" ||
        source.behavior !== "navigate" || !windowIds.has(String(source.targetWindowId)) ||
        !bounded(source.order, -10000, 10000) || !bounded(source.priority, 0, 1000) ||
        !text(source.text, 60) || !localized(source.textI18n, 60) ||
        !text(source.icon, 80) || (source.icon !== "" && !assets.has(String(source.icon))) ||
        !text(source.recommendedHotkey, 24) || !chromeStyle(source.style) ||
        (source.platformOnly !== undefined && !platforms.has(String(source.platformOnly))) ||
        (source.hotkeyHint !== undefined && !hotkeyHint(source.hotkeyHint))) fail("entry point");
    entryIds.add(source.id);
  }
  const builtInButtons = raw.builtInButtons === undefined ? [] : raw.builtInButtons;
  if (!Array.isArray(builtInButtons) || builtInButtons.length > 7 ||
      new Set(builtInButtons.map(value => record(value) ? value.id : undefined)).size !== builtInButtons.length ||
      builtInButtons.some(value => !record(value) ||
        !["settings", "crafting", "shop.open", "buyer.open", "donation.open", "shop.switch", "buyer.switch"].includes(String(value.id)) ||
        !hotkeyHint(value.hotkeyHint))) fail("built-in button");
  const hudWidgets = raw.hudWidgets === undefined ? [] : raw.hudWidgets;
  if (!Array.isArray(hudWidgets)) fail("hud widgets");
  const widgetIds = new Set<string>();
  const widgetKeys = new Set(["id", "zone", "order", "priority", "anchor", "pivot", "x", "y", "width", "height", "platformOnly",
    "frameColor", "frameAsset", "primitives"]);
  for (const source of hudWidgets) {
    if (!record(source) || Object.keys(source).some(key => !widgetKeys.has(key)) ||
        !id(source.id) || windowIds.has(source.id) || widgetIds.has(source.id) ||
        !hudZones.has(String(source.zone)) || !optionalAnchor(source.anchor) ||
        (source.platformOnly !== undefined && !platforms.has(String(source.platformOnly))) ||
        !optionalAnchor(source.pivot) ||
        (source.zone === "screen" && source.anchor === undefined) ||
        (source.zone !== "screen" && (source.anchor !== undefined || source.pivot !== undefined ||
          source.x !== undefined || source.y !== undefined)) ||
        (source.x !== undefined && !layoutNumber(source.x)) ||
        (source.y !== undefined && !layoutNumber(source.y)) ||
        !bounded(source.order, -10000, 10000) ||
        !bounded(source.priority, 0, 1000) || !layoutNumber(source.width) ||
        !bounded(source.width, 1, 4096) || !layoutNumber(source.height) ||
        !bounded(source.height, 1, 4096) || !optionalColor(source.frameColor) ||
        (source.frameAsset !== undefined && !assets.has(String(source.frameAsset))) ||
        !Array.isArray(source.primitives) || source.primitives.length > 128)
      fail("hud widget");
    widgetIds.add(source.id);
    for (const element of source.primitives as unknown[]) {
      if (record(element) && actionKinds.has(String(element.kind)) &&
          element.behavior === "navigate" && !windowIds.has(String(element.targetWindowId)) &&
          !knownWindowIds.has(String(element.targetWindowId))) fail("navigation target");
    }
  }
  if (hudWidgets.length > 0) {
    // Run the same primitive, hierarchy, asset, and action checks used for windows.
    validatePrimitiveUiPack({ format: 1, windows: [
      ...windows,
      ...hudWidgets.map(source => ({ id: source.id, template: "primitive_canvas", size: "normal",
        title: "", summary: "", items: [], width: source.width, height: source.height,
        frameColor: source.frameColor, frameAsset: source.frameAsset,
        primitives: source.primitives })),
    ], entryPoints });
  }
  return { windows: windows as ServerUiWindowPayload[], entryPoints: entryPoints as ServerUiEntryPointPayload[],
    builtInButtons: builtInButtons as PrimitiveUiPack["builtInButtons"],
    hudWidgets: hudWidgets as ServerUiHudWidgetPayload[] };
}

/** Read a small operator-owned pack and publish only fully validated revisions. */
export class PrimitiveUiPackStore {
  private pack: PrimitiveUiPack = emptyPack();
  private seenHash = "";
  private rejectedHash = "";

  constructor(private readonly path: string, private readonly onError: (error: Error) => void = () => {}) {
    this.refresh();
  }

  current(): PrimitiveUiPack { return this.pack; }

  refresh(): boolean {
    let hash = "";
    try {
      const bytes = existsSync(this.path) ? readFileSync(this.path) : Buffer.from("", "utf8");
      hash = createHash("sha256").update(bytes).digest("hex");
      if (hash === this.seenHash || hash === this.rejectedHash) return false;
      if (bytes.length > 262_144) fail("file exceeds 256 KiB");
      const next = bytes.length === 0 ? emptyPack() : validatePrimitiveUiPack(JSON.parse(bytes.toString("utf8")));
      this.pack = next;
      this.seenHash = hash;
      this.rejectedHash = "";
      return true;
    } catch (error) {
      this.rejectedHash = hash;
      const failure = error instanceof Error ? error : new Error(String(error));
      this.onError(failure);
      return false;
    }
  }
}

export type PrimitiveUiAction = { actionId: string; selection: string };

/** A generic click never authorizes a domain command by itself. */
export function resolvePrimitiveUiAction(pack: PrimitiveUiPack, payload: unknown, revision: number):
    PrimitiveUiAction | "rejected" | undefined {
  if (!record(payload) || typeof payload.windowId !== "string") return undefined;
  const window = pack.windows.find(candidate => candidate.id === payload.windowId) ??
    pack.hudWidgets?.find(candidate => candidate.id === payload.windowId);
  if (!window) return undefined;
  if (payload.revision !== revision || !id(payload.actionId) || !text(payload.selection, 80)) return "rejected";
  const activePrimitives = "modalPrimitives" in window && window.modalPrimitives?.length
    ? window.modalPrimitives : window.primitives;
  const inputAction = activePrimitives?.find(candidate => candidate.kind === "input" &&
    candidate.changeActionId === payload.actionId);
  if (inputAction) {
    if ((payload.selection as string).length > (inputAction.maxLength ?? 0)) return "rejected";
    return { actionId: payload.actionId, selection: payload.selection as string };
  }
  const candidates = activePrimitives?.filter(candidate => actionKinds.has(candidate.kind) &&
    candidate.behavior === "server" && candidate.actionId === payload.actionId) ?? [];
  const button = candidates.find(candidate => candidate.kind === "button" && !candidate.inputId &&
      (candidate.selection ?? "") === payload.selection) ??
    candidates.find(candidate => candidate.kind !== "button" || Boolean(candidate.inputId));
  if (!button || !button.enabled) return "rejected";
  if (button.inputId) {
    const input = activePrimitives?.find(candidate => candidate.kind === "input" && candidate.id === button.inputId);
    if (!input || (payload.selection as string).length > (input.maxLength ?? 0)) return "rejected";
  } else if (button.kind === "toggle") {
    if (payload.selection !== (button.value ? "false" : "true")) return "rejected";
  } else if (button.kind === "tabs" || button.kind === "dropdown") {
    if (!button.options?.includes(payload.selection as string)) return "rejected";
  } else if (button.kind === "slider" || button.kind === "stepper") {
    const number = Number(payload.selection);
    if (!Number.isFinite(number) || String(number) !== payload.selection ||
        number < (button.min ?? 0) || number > (button.max ?? 0)) return "rejected";
    const steps = (number - (button.min ?? 0)) / (button.step ?? 1);
    if (Math.abs(steps - Math.round(steps)) > 0.001) return "rejected";
    if (button.kind === "stepper" &&
        Math.abs(number - (button.value ?? 0)) > (button.step ?? 1) + 0.001) return "rejected";
  } else if (payload.selection !== (button.selection ?? "")) return "rejected";
  return { actionId: button.actionId!, selection: payload.selection as string };
}
