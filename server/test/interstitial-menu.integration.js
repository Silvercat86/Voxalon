const assert = require("node:assert/strict");
const WebSocket = require("ws");

const capabilities = ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1",
  "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1",
  "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1",
  "server-ui-v1", "primitive-ui-v1", "primitive-ui-v2", "primitive-ui-v3",
  "primitive-ui-v4", "primitive-ui-v5", "primitive-ui-v6", "primitive-ui-v7",
  "primitive-ui-v8", "server-ui-patch-v1", "online-ads-v1"];

function waitFor(socket, predicate) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", onMessage); reject(new Error("Ad response timeout")); }, 5_000);
    function onMessage(data, binary) {
      if (binary) return;
      const message = JSON.parse(data.toString());
      if (!predicate(message)) return;
      clearTimeout(timer); socket.off("message", onMessage); resolve(message);
    }
    socket.on("message", onMessage);
  });
}

function send(socket, type, payload) {
  socket.send(JSON.stringify({ v: 1, type, payload }));
}

(async () => {
  const socket = new WebSocket(process.env.SERVER_URL);
  try {
    await new Promise((resolve, reject) => { socket.once("open", resolve); socket.once("error", reject); });
    const manifestPromise = waitFor(socket, message => message.type === "ui_manifest");
    send(socket, "join", { capabilities });
    const manifest = (await manifestPromise).payload;
    assert.ok(manifest.windows.some(window => window.id === "shop.buy"));
    send(socket, "gameplay_ready", {});
    await new Promise(resolve => setTimeout(resolve, 1_100));

    const firstOffer = waitFor(socket, message => message.type === "ad_offer");
    send(socket, "ui_opened", { windowId: "not.a.window", openId: "a".repeat(32) });
    send(socket, "ui_opened", { windowId: "shop.buy", openId: "b".repeat(32) });
    const first = (await firstOffer).payload;
    assert.equal(first.placement, "interstitial");
    assert.equal(first.windowId, "shop.buy");
    assert.equal(first.openId, "b".repeat(32));
    send(socket, "ad_finished", { id: first.id, result: "unavailable" });

    const secondOffer = waitFor(socket, message => message.type === "ad_offer");
    send(socket, "ui_opened", { windowId: "shop.sell", openId: "c".repeat(32) });
    const second = (await secondOffer).payload;
    assert.equal(second.windowId, "shop.sell");
    assert.equal(second.openId, "c".repeat(32));
    send(socket, "ad_started", { id: second.id });
    send(socket, "ad_finished", { id: second.id, result: "completed" });

    let unexpectedOffer = false;
    function onMessage(data, binary) {
      if (!binary && JSON.parse(data.toString()).type === "ad_offer") unexpectedOffer = true;
    }
    socket.on("message", onMessage);
    send(socket, "ui_opened", { windowId: "shop.buy", openId: "d".repeat(32) });
    await new Promise(resolve => setTimeout(resolve, 250));
    socket.off("message", onMessage);
    assert.equal(unexpectedOffer, false, "A played ad must start the cooldown");
    console.log("Menu-triggered interstitial, window binding, unavailable retry, and cooldown: OK");
  } finally { socket.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
