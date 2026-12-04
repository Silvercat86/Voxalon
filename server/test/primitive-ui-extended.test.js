const assert = require("node:assert/strict");
const { validatePrimitiveUiPack, compatiblePrimitiveUiPack, resolvePrimitiveUiAction } =
  require("../dist/application/primitive-ui-pack");

const element = (id, kind, extra = {}) => ({
  id, kind, x: 0, y: 0, width: 200, height: 50, text: "", fontSize: 0, ...extra,
});
const action = (id, kind, actionId, extra = {}) => element(id, kind, {
  text: id, fontSize: 24, enabled: true, behavior: "server", actionId, ...extra,
});
const primitives = [
  element("surface", "panel"),
  element("group", "group"),
  element("scroll", "scroll"),
  element("list", "list", { parentId: "scroll", filterInputId: "search", sort: "text_asc",
    page: 0, pageSize: 8 }),
  element("grid", "grid", { columns: 2, spacing: 4 }),
  element("row", "row"),
  element("section", "section", { text: "Section", fontSize: 24 }),
  element("spacer", "spacer"),
  element("divider", "divider"),
  element("image", "image", { asset: "gold_coin" }),
  element("item-icon", "item_icon", { itemId: 1 }),
  element("item-slot", "item_slot", { containerKind: "player_inventory", slot: 0 }),
  element("progress", "progress", { min: 0, max: 100, value: 35 }),
  element("compass", "compass", { targetX: 100, targetZ: -50 }),
  element("stats", "stat_icons", { asset: "heart", min: 0, max: 10, value: 8 }),
  element("timer", "timer", { text: "До события: ", fontSize: 24, endsAt: 1900000000000 }),
  element("distance", "distance", { fontSize: 24, targetX: 100, targetZ: -50 }),
  element("badge", "badge", { text: "3", fontSize: 24 }),
  element("notice", "notification", { text: "Saved", fontSize: 24, durationSeconds: 4 }),
  element("avatar", "avatar", { text: "A", fontSize: 24 }),
  element("label", "text", { text: "Example", fontSize: 24 }),
  element("search", "input", { text: "Search", fontSize: 24, maxLength: 40,
    changeActionId: "search.changed" }),
  action("click", "button", "click.action"),
  action("tabs", "tabs", "tabs.action", { options: ["All", "Online"], selectedIndex: 0,
    optionsI18n: { ru: ["Все", "В сети"], en: ["All", "Online"] } }),
  action("toggle", "toggle", "toggle.action", { value: 0 }),
  action("slider", "slider", "slider.action", { min: 0, max: 10, value: 5, step: 1 }),
  action("stepper", "stepper", "stepper.action", { min: 0, max: 10, value: 5, step: 1 }),
  action("dropdown", "dropdown", "dropdown.action", { options: ["A", "B"], selectedIndex: 0 }),
];
const pack = { format: 1, windows: [{ id: "test.ui", template: "primitive_canvas", title: "Test",
  size: "normal", summary: "", items: [], primitives }], entryPoints: [] };
assert.equal(validatePrimitiveUiPack(pack).windows[0].primitives.length, primitives.length);
assert.equal(compatiblePrimitiveUiPack(pack, 2).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(pack, 3).windows.length, 1);
assert.equal(compatiblePrimitiveUiPack(pack, 4).windows.length, 1);
assert.equal(compatiblePrimitiveUiPack(pack, 6).windows.length, 1);
const styled = structuredClone(pack);
styled.windows[0].frameColor = "#FFFFFFFF";
styled.windows[0].windowAnchor = "center";
styled.windows[0].windowX = 20;
styled.windows[0].titleStyle = { anchor: "top_left", x: 30, y: 20,
  width: 500, height: 50, fontSize: 32, color: "#FFFFFFFF", padding: 5 };
styled.windows[0].closeStyle = { anchor: "top_right", pivot: "top_left", x: 20, y: 0,
  width: 90, height: 90, fontSize: 48, color: "#FFFFFFFF" };
styled.windows[0].primitives[0].anchor = "bottom_right";
styled.windows[0].primitives[0].x = -20;
styled.windows[0].primitives[0].y = -20;
styled.windows[0].primitives[0].backgroundColor = "#112233FF";
styled.entryPoints = [{ id: "test.open", template: "hud_button", zone: "top_right_actions",
  order: 0, priority: 0, text: "Open", icon: "", behavior: "navigate",
  targetWindowId: "test.ui", recommendedHotkey: "", style: {
    anchor: "bottom_left", x: 20, y: -20, width: 180, height: 70,
    fontSize: 24, color: "#FFFFFFFF" } }];
assert.equal(validatePrimitiveUiPack(styled).windows.length, 1);
assert.equal(compatiblePrimitiveUiPack(styled, 4).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(styled, 5).entryPoints.length, 1);
const v6 = structuredClone(pack);
v6.windows[0].primitives.find(value => value.id === "item-icon").componentsNbt = "AQ==";
Object.assign(v6.windows[0].primitives.find(value => value.id === "label"), {
  autoSize: true, minFontSize: 12,
});
v6.windows[0].titleStyle = { x: 20, y: 20, width: 400, height: 50, fontSize: 38,
  autoSize: true, minFontSize: 18 };
assert.equal(validatePrimitiveUiPack(v6).windows.length, 1);
assert.equal(compatiblePrimitiveUiPack(v6, 5).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(v6, 6).windows.length, 1);
const invalidAutoSize = structuredClone(v6);
invalidAutoSize.windows[0].primitives.find(value => value.id === "label").minFontSize = 30;
assert.throws(() => validatePrimitiveUiPack(invalidAutoSize), /primitive/);
const invalidComponents = structuredClone(v6);
invalidComponents.windows[0].primitives.find(value => value.id === "label").componentsNbt = "AQ==";
assert.throws(() => validatePrimitiveUiPack(invalidComponents), /item components/);
const invalidStyle = structuredClone(styled);
invalidStyle.windows[0].titleStyle.color = "red";
assert.throws(() => validatePrimitiveUiPack(invalidStyle), /window/);
const invoke = (actionId, selection) => resolvePrimitiveUiAction(pack,
  { windowId: "test.ui", revision: 1, actionId, selection }, 1);
assert.deepEqual(invoke("toggle.action", "true"), { actionId: "toggle.action", selection: "true" });
assert.equal(invoke("toggle.action", "false"), "rejected");
assert.deepEqual(invoke("tabs.action", "Online"), { actionId: "tabs.action", selection: "Online" });
assert.equal(invoke("tabs.action", "Unknown"), "rejected");
assert.deepEqual(invoke("slider.action", "7"), { actionId: "slider.action", selection: "7" });
assert.equal(invoke("slider.action", "7.5"), "rejected");
assert.deepEqual(invoke("stepper.action", "6"), { actionId: "stepper.action", selection: "6" });
assert.equal(invoke("stepper.action", "8"), "rejected");
assert.equal(invoke("click.action", "wrong"), "rejected");
const selectionButtons = structuredClone(pack);
selectionButtons.windows[0].primitives.push(
  action("select-a", "button", "select.item", { selection: "a" }),
  action("select-b", "button", "select.item", { selection: "b" }));
assert.equal(validatePrimitiveUiPack(selectionButtons).windows[0].primitives.length,
  primitives.length + 2);
assert.deepEqual(resolvePrimitiveUiAction(selectionButtons,
  { windowId: "test.ui", revision: 1, actionId: "select.item", selection: "b" }, 1),
{ actionId: "select.item", selection: "b" });
const duplicateSelection = structuredClone(selectionButtons);
duplicateSelection.windows[0].primitives.push(
  action("select-a-again", "button", "select.item", { selection: "a" }));
assert.throws(() => validatePrimitiveUiPack(duplicateSelection), /duplicate action/);
const invalid = structuredClone(pack);
invalid.windows[0].primitives.find(value => value.id === "scroll").parentId = "list";
assert.throws(() => validatePrimitiveUiPack(invalid), /parent cycle/);
const badFilter = structuredClone(pack);
badFilter.windows[0].primitives.find(value => value.id === "list").filterInputId = "missing";
assert.throws(() => validatePrimitiveUiPack(badFilter), /list filter/);
const emptyItem = structuredClone(pack);
emptyItem.windows[0].primitives.find(value => value.id === "item-icon").itemId = 0;
assert.throws(() => validatePrimitiveUiPack(emptyItem), /item source/);
const imageAssets = [
  "window", "slot", "button", "button_pressed", "selection", "toolbelt", "inventory_panel",
  "gold_coin", "meteor_arrow", "furnace_fire", "furnace_arrow",
  "heart", "heart_empty", "heart_full", "heart_half",
  "armor", "armor_empty", "armor_full", "armor_half",
  "hunger", "hunger_empty", "hunger_full",
  "empty_armor_slot_helmet", "empty_armor_slot_chestplate",
  "empty_armor_slot_leggings", "empty_armor_slot_boots",
  "voxalon_logo", "main_menu_background",
  "mobile_attack", "mobile_place", "mobile_jump", "mobile_joystick",
];
for (const asset of imageAssets) {
  const withImage = structuredClone(pack);
  withImage.windows[0].primitives.find(value => value.id === "image").asset = asset;
  withImage.entryPoints = [{ id: "test.open", template: "hud_button", zone: "top_right_actions",
    order: 0, priority: 0, text: "Open", icon: asset, behavior: "navigate",
    targetWindowId: "test.ui", recommendedHotkey: "" }];
  assert.doesNotThrow(() => validatePrimitiveUiPack(withImage), asset);
  assert.equal(compatiblePrimitiveUiPack(withImage, 4).windows.length, 1);
  assert.equal(compatiblePrimitiveUiPack(withImage, 3).windows.length,
    ["gold_coin", "meteor_arrow", "slot", "heart", "armor", "hunger", "button", "window"].includes(asset) ? 1 : 0);
}
const unknownImage = structuredClone(pack);
unknownImage.windows[0].primitives.find(value => value.id === "image").asset = "remote_texture";
assert.throws(() => validatePrimitiveUiPack(unknownImage), /properties/);
const unknownHudIcon = structuredClone(pack);
unknownHudIcon.entryPoints = [{ id: "test.open", template: "hud_button", zone: "top_right_actions",
  order: 0, priority: 0, text: "Open", icon: "remote_texture", behavior: "navigate",
  targetWindowId: "test.ui", recommendedHotkey: "" }];
assert.throws(() => validatePrimitiveUiPack(unknownHudIcon), /entry point/);
console.log("extended primitive UI contract passed");
