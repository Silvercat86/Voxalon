const assert = require("node:assert/strict");
const { readFileSync, mkdtempSync, writeFileSync, unlinkSync, rmdirSync } = require("node:fs");
const { join } = require("node:path");
const { tmpdir } = require("node:os");
const { PrimitiveUiPackStore, validatePrimitiveUiPack, resolvePrimitiveUiAction } =
  require("../dist/application/primitive-ui-pack");
const { createServerUiState } = require("../dist/application/server-ui-service");
const { regionUiPackForPlayer } = require("../dist/application/region-ui");

const path = join(__dirname, "../content/ServerUi/pack.example.json");
const source = JSON.parse(readFileSync(path, "utf8"));
const pack = validatePrimitiveUiPack(source);
assert.equal(pack.windows.length, 2);
assert.equal(new PrimitiveUiPackStore(path).current().entryPoints[0].targetWindowId, "server.menu");

const manyWindows = {
  format: 1,
  windows: Array.from({ length: 40 }, (_, index) => ({
    id: `extra.window.${index}`, template: "primitive_canvas", title: `Window ${index}`,
    size: "normal", summary: "", items: [], primitives: [],
  })),
  entryPoints: Array.from({ length: 40 }, (_, index) => ({
    id: `extra.open.${index}`, template: "hud_button", zone: "top_right_actions",
    order: index, priority: 50, text: `Open ${index}`, icon: "", behavior: "navigate",
    targetWindowId: `extra.window.${index}`, recommendedHotkey: "",
  })),
};
assert.ok(Buffer.byteLength(JSON.stringify(manyWindows)) < 262_144);
const manyPack = validatePrimitiveUiPack(manyWindows);
const manyState = createServerUiState({ uiRevision: 6, coins: 0, rubies: 0 }, [], [], manyPack);
assert.equal(manyState.windows.length, 42);
assert.equal(manyState.entryPoints.length, 42);

const screenElement = {
  id: "hud.corner.notice", zone: "screen", anchor: "top_right", pivot: "top_right",
  x: -24, y: 24, order: 10, priority: 80, width: 360, height: 120,
  frameAsset: "button_pressed", primitives: [
    { id: "notice.text", kind: "text", x: 20, y: 18, width: 320, height: 40,
      text: "Event", fontSize: 24, fontRole: "body", fontStyle: "bold" },
    { id: "notice.open", kind: "button", x: 20, y: 65, width: 160, height: 40,
      text: "Open", fontSize: 20, enabled: true, behavior: "navigate",
      targetWindowId: "extra.window.0" },
  ],
};
const hudPack = validatePrimitiveUiPack({ ...manyWindows, hudWidgets: [screenElement] });
assert.equal(hudPack.hudWidgets[0].anchor, "top_right");
assert.equal(createServerUiState({ uiRevision: 6, coins: 0, rubies: 0 }, [], [], hudPack)
  .hudWidgets[0].id, screenElement.id);
assert.throws(() => validatePrimitiveUiPack({ ...manyWindows,
  hudWidgets: [{ ...screenElement, zone: "missing" }] }), /hud widget/);

const state = createServerUiState({ uiRevision: 4, coins: 0, rubies: 0 }, [], [], pack);
assert.ok(state.windows.some(window => window.id === "server.regions" &&
  window.template === "primitive_canvas"));
assert.ok(state.entryPoints.some(entry => entry.targetWindowId === "server.menu"));
const click = { windowId: "server.regions", revision: 4, actionId: "region.status", selection: "" };
assert.deepEqual(resolvePrimitiveUiAction(pack, click, 4), { actionId: "region.status", selection: "" });
assert.equal(resolvePrimitiveUiAction(pack, { ...click, revision: 3 }, 4), "rejected");
assert.equal(resolvePrimitiveUiAction(pack, { ...click, selection: "unapproved" }, 4), "rejected");
assert.equal(resolvePrimitiveUiAction(pack, { ...click, actionId: "delete.region" }, 4), "rejected");

const withInput = structuredClone(source);
withInput.windows[1].primitives.push({ id: "friendName", kind: "input", x: 45, y: 360,
  width: 400, height: 70, text: "Player ID", fontSize: 24, maxLength: 20 });
withInput.windows[1].primitives.push({ id: "friendAdd", kind: "button", x: 45, y: 450,
  width: 400, height: 70, text: "Add", fontSize: 24, enabled: true, behavior: "server",
  actionId: "friend.add", inputId: "friendName" });
const inputPack = validatePrimitiveUiPack(withInput);
assert.deepEqual(resolvePrimitiveUiAction(inputPack,
  { windowId: "server.regions", revision: 4, actionId: "friend.add", selection: "player-42" }, 4),
{ actionId: "friend.add", selection: "player-42" });
assert.equal(resolvePrimitiveUiAction(inputPack,
  { windowId: "server.regions", revision: 4, actionId: "friend.add", selection: "x".repeat(21) }, 4),
"rejected");

const invalid = structuredClone(source);
invalid.windows[0].primitives[2].targetWindowId = "missing.window";
assert.throws(() => validatePrimitiveUiPack(invalid), /navigation target/);

const directory = mkdtempSync(join(tmpdir(), "primitive-ui-pack-"));
const livePath = join(directory, "pack.json");
try {
  writeFileSync(livePath, JSON.stringify(source));
  let errors = 0;
  const live = new PrimitiveUiPackStore(livePath, () => errors++);
  assert.equal(live.current().windows.length, 2);
  writeFileSync(livePath, JSON.stringify(invalid));
  assert.equal(live.refresh(), false);
  assert.equal(live.refresh(), false);
  assert.equal(errors, 1);
  assert.equal(live.current().windows.length, 2);
  const updated = structuredClone(source);
  updated.windows[0].primitives[1].text = "Updated remotely";
  writeFileSync(livePath, JSON.stringify(updated));
  assert.equal(live.refresh(), true);
  assert.equal(live.current().windows[0].primitives[1].text, "Updated remotely");
} finally {
  unlinkSync(livePath);
  rmdirSync(directory);
}
console.log("primitive UI pack contract passed");

const activePath = join(__dirname, "../content/ServerUi/pack.json");
const activePack = validatePrimitiveUiPack(JSON.parse(readFileSync(activePath, "utf8")));
assert.equal(activePack.entryPoints.find(entry => entry.id === "regions.open").hotkeyHint.text, "L");
assert.deepEqual(activePack.builtInButtons.map(button => [button.id, button.hotkeyHint.text]),
  [["settings", "Tab"], ["crafting", "E"], ["shop.open", "N"], ["buyer.open", "B"],
    ["shop.switch", "N"], ["buyer.switch", "B"]]);
const activeState = createServerUiState({ uiRevision: 6, coins: 0, rubies: 0 }, [], [], activePack);
assert.equal(activeState.builtInButtons.find(button => button.id === "crafting").hotkeyHint.anchor,
  "top_right");
assert.equal(activeState.builtInButtons.find(button => button.id === "crafting").hotkeyHint.pivot,
  "bottom_right");
assert.equal(activeState.entryPoints.find(entry => entry.id === "regions.open").hotkeyHint.text, "L");
assert.equal(activeState.entryPoints.find(entry => entry.id === "regions.open").hotkeyHint.pivot,
  "bottom_right");
assert.equal(activeState.entryPoints.find(entry => entry.id === "shop.open").hotkeyHint.text, "N");
assert.equal(activeState.entryPoints.find(entry => entry.id === "shop.open").hotkeyHint.anchor,
  "bottom_left");
assert.equal(activeState.entryPoints.find(entry => entry.targetWindowId === "shop.buy").id,
  "shop.switch.hint");
assert.equal(activeState.entryPoints.find(entry => entry.targetWindowId === "shop.sell").id,
  "buyer.switch.hint");
assert.equal(activeState.entryPoints.find(entry => entry.id === "shop.switch.hint").hotkeyHint.anchor,
  "bottom_right");
assert.equal(activeState.entryPoints.find(entry => entry.id === "buyer.switch.hint").hotkeyHint.pivot,
  "bottom_left");
assert.equal(activeState.entryPoints.find(entry => entry.id === "shop.switch.hint").style.hidden,
  true);
const platformPack = structuredClone(source);
platformPack.entryPoints[0].platformOnly = "desktop";
platformPack.windows[0].primitives[0].platformOnly = "mobile";
assert.equal(validatePrimitiveUiPack(platformPack).entryPoints[0].platformOnly, "desktop");
platformPack.entryPoints[0].platformOnly = "console";
assert.throws(() => validatePrimitiveUiPack(platformPack), /entry point/);
assert.deepEqual(activePack.entryPoints.map(entry =>
  [entry.id, entry.targetWindowId, entry.recommendedHotkey]),
[["regions.open", "server.regions", "L"],
 ["rewarded.open", "server.ad.daily_iron_sword", ""]]);
const region = (pack, id) => pack.windows.find(window => window.id === "server.regions")
  .primitives.find(primitive => primitive.id === id);
const emptyRegions = regionUiPackForPlayer(activePack, "owner", []);
assert.equal(region(emptyRegions, "regions.count").text, "Ваших регионов: 0");
assert.equal(region(emptyRegions, "regions.row.0").text, "У вас пока нет регионов.");
assert.equal(region(emptyRegions, "regions.row.1").text, "");
const claims = [
  { ownerId: "other", center: { x: 1, y: 2, z: 3 }, tier: "netherite", memberIds: [] },
  { ownerId: "owner", center: { x: 30, y: 20, z: -8 }, tier: "diamond", memberIds: ["friend"] },
  { ownerId: "owner", center: { x: -40, y: 10, z: 5 }, tier: "gold", memberIds: [] },
];
const playerPack = regionUiPackForPlayer(activePack, "owner", claims);
const playerState = createServerUiState({ uiRevision: 5, coins: 0, rubies: 0 }, [], [], playerPack);
assert.ok(playerState.entryPoints.some(entry => entry.id === "regions.open"));
assert.equal(region(playerPack, "regions.count").textI18n.en, "Your regions: 2");
assert.match(region(playerPack, "regions.row.0").text, /Золотой · -40, 10, 5 · радиус \d+ · участников 0/);
assert.match(region(playerPack, "regions.row.1").textI18n.en, /Diamond · 30, 20, -8 · radius \d+ · members 1/);
assert.ok(!JSON.stringify(playerState).includes("1, 2, 3"));
assert.equal(region(activePack, "regions.row.0").text, "");
assert.equal(region(regionUiPackForPlayer(activePack, "other", claims), "regions.count").text, "Ваших регионов: 1");
assert.deepEqual(resolvePrimitiveUiAction(activePack,
  { windowId: "server.regions", revision: 5, actionId: "refresh", selection: "" }, 5),
{ actionId: "refresh", selection: "" });
console.log("active regions UI pack passed");
