const assert = require("node:assert/strict");
const { readFile } = require("node:fs/promises");
const path = require("node:path");
const WebSocket = require("ws");

const capabilities = ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1",
  "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1",
  "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1",
  "server-ui-v1", "primitive-ui-v1", "primitive-ui-v2", "primitive-ui-v3",
  "primitive-ui-v4", "primitive-ui-v5", "primitive-ui-v6", "primitive-ui-v7",
  "primitive-ui-v8", "server-ui-patch-v1", "online-ads-v1"];

function waitFor(socket, predicate) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", onMessage); reject(new Error("Ad response timeout")); }, 5000);
    function onMessage(data, binary) {
      if (binary) return;
      const message = JSON.parse(data.toString());
      if (!predicate(message)) return;
      clearTimeout(timer); socket.off("message", onMessage); resolve(message);
    }
    socket.on("message", onMessage);
  });
}

(async () => {
  const socket = new WebSocket(process.env.SERVER_URL);
  try {
    await new Promise((resolve, reject) => { socket.once("open", resolve); socket.once("error", reject); });
    const welcomePromise = waitFor(socket, message => message.type === "welcome");
    const manifestPromise = waitFor(socket, message => message.type === "ui_manifest");
    socket.send(JSON.stringify({ v: 1, type: "join", payload: { capabilities } }));
    const welcome = (await welcomePromise).payload;
    const manifest = (await manifestPromise).payload;
    const window = manifest.windows.find(value => value.id === "server.ad.daily_iron_sword");
    assert.ok(window, "A fresh player should receive the concrete offer window");
    assert.ok(manifest.entryPoints.some(value => value.id === "rewarded.open"));
    assert.equal(window.primitives.find(value => value.id === "reward.watch").enabled, true);
    socket.send(JSON.stringify({ v: 1, type: "gameplay_ready", payload: {} }));

    const offered = waitFor(socket, message => message.type === "ad_offer");
    socket.send(JSON.stringify({ v: 1, type: "ui_action", requestId: 301,
      payload: { windowId: window.id, revision: manifest.uiRevision,
        actionId: "rewarded.watch.daily_iron_sword", selection: "" } }));
    const ad = (await offered).payload;
    assert.equal(ad.placement, "rewarded");
    assert.equal(ad.placementId, "daily-iron-sword");
    socket.send(JSON.stringify({ v: 1, type: "ad_started", payload: { id: ad.id } }));

    const updated = waitFor(socket, message => (message.type === "ui_patch" || message.type === "ui_state") &&
      message.requestId === 302);
    socket.send(JSON.stringify({ v: 1, type: "ad_finished", requestId: 302,
      payload: { id: ad.id, result: "completed" } }));
    await updated;
    const saved = JSON.parse(await readFile(path.join(process.env.PLAYER_STATE_PATH,
      welcome.playerId + ".json"), "utf8"));
    assert.equal(saved.rewardedAdOffers.daily_iron_sword.offerId, ad.id);
    assert.ok(saved.rewardedAdOffers.daily_iron_sword.redeemedAt > 0);
    assert.equal(saved.inventory.slots.filter(slot => slot.itemId === 503)
      .reduce((sum, slot) => sum + slot.count, 0), 1);

    const replay = waitFor(socket, message => message.type === "error" && message.requestId === 303);
    socket.send(JSON.stringify({ v: 1, type: "ad_finished", requestId: 303,
      payload: { id: ad.id, result: "completed" } }));
    assert.equal((await replay).payload.code, "invalid_state");
    console.log("Rewarded offer UI, exact-ID grant, persistence, and replay rejection: OK");
  } finally { socket.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });

