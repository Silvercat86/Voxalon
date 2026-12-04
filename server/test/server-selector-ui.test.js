const assert = require("node:assert/strict");
const { buildServerSelectorWindow, serverSelectorRevision } = require("../dist/server-selector-ui");
const { validatePrimitiveUiPack } = require("../dist/application/primitive-ui-pack");

const servers = [{
  id: "survival-1", clusterId: "eu-an", name: "Voxalon Survival",
  nameI18n: { ru: "Voxalon Выживание", en: "Voxalon Survival" },
  description: "Анархия", descriptionI18n: { ru: "Анархия", en: "Anarchy" },
  modeId: "survival", worldId: "world-1", webSocketUrl: "wss://game.invalid/ws",
  protocolVersion: 1, clientVersion: "0.1.0", sessionApiUrl: "", onlinePlayers: 17,
}];

const window = buildServerSelectorWindow(servers, "survival-1");
const pack = validatePrimitiveUiPack({ format: 1, windows: [window], entryPoints: [] });
const selector = pack.windows[0];
assert.equal(selector.id, "identity.server_selector");
assert.equal(selector.template, "primitive_canvas");
assert.equal(selector.items.length, 0);
assert.equal(selector.primitives.find(value => value.id === "identity.server.0.online").textI18n.ru,
  "Игроков: 17");
assert.equal(selector.primitives.find(value => value.id === "identity.server.0.recent").textI18n.en,
  "Recent");
assert.equal(selector.primitives.find(value => value.id === "identity.server.0.button").selection,
  "survival-1");
const allMode = selector.primitives.find(value => value.id === "identity.servers.mode.0");
const survivalMode = selector.primitives.find(value => value.id === "identity.servers.mode.1");
assert.equal(allMode.selection, "all");
assert.equal(allMode.asset, "button_pressed");
assert.equal(allMode.enabled, false);
assert.equal(survivalMode.actionId, "identity.mode.1");
assert.equal(survivalMode.asset, "button");
assert.equal(survivalMode.enabled, true);
assert.equal(selector.primitives.find(value => value.id === "identity.servers.refresh").actionId,
  "identity.refresh");
const updated = buildServerSelectorWindow([{ ...servers[0], onlinePlayers: 18 }], "survival-1");
assert.notEqual(serverSelectorRevision(window, servers), serverSelectorRevision(updated,
  [{ ...servers[0], onlinePlayers: 18 }]));
const selected = buildServerSelectorWindow(servers, "survival-1", "survival");
validatePrimitiveUiPack({ format: 1, windows: [selected], entryPoints: [] });
assert.equal(selected.primitives.find(value => value.id === "identity.servers.mode.0").asset, "button");
assert.equal(selected.primitives.find(value => value.id === "identity.servers.mode.1").asset, "button_pressed");
assert.equal(selected.primitives.find(value => value.id === "identity.servers.mode.1").enabled, false);
assert.ok(selector.primitives.every(value => value.kind === "button" || value.parentId === undefined ||
  selector.primitives.some(parent => parent.id === value.parentId)));
console.log("Identity server selector UI: OK");
