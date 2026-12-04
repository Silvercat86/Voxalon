const assert = require("node:assert/strict");
const WebSocket = require("ws");

const url = process.env.SERVER_URL ?? "ws://localhost:3000";
const capabilities = ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1",
  "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1",
  "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1",
  "server-ui-v1", "primitive-ui-v1", "primitive-ui-v2", "primitive-ui-v3",
  "primitive-ui-v4", "primitive-ui-v5", "primitive-ui-v6", "primitive-ui-v7",
  "primitive-ui-v8", "primitive-hud-v1", "server-ui-patch-v1"];

function waitFor(socket, predicate) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      socket.off("message", onMessage);
      reject(new Error("UI response timeout"));
    }, 5000);
    function onMessage(data, binary) {
      if (binary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "error") {
        clearTimeout(timeout); socket.off("message", onMessage);
        reject(new Error(message.payload?.message ?? "UI action rejected"));
        return;
      }
      if (!predicate(message)) return;
      clearTimeout(timeout); socket.off("message", onMessage); resolve(message);
    }
    socket.on("message", onMessage);
  });
}

(async () => {
  const socket = new WebSocket(url);
  try {
    await new Promise((resolve, reject) => {
      socket.once("open", resolve);
      socket.once("error", reject);
    });
    const manifest = waitFor(socket, message => message.type === "ui_manifest");
    socket.send(JSON.stringify({ v: 1, type: "join", payload: { capabilities } }));
    const initial = (await manifest).payload;
    assert.ok(Array.isArray(initial.hudWidgets));
    socket.send(JSON.stringify({ v: 1, type: "gameplay_ready", payload: {} }));
    const shop = initial.windows.find(window => window.id === "shop.buy");
    const offers = shop.primitives.filter(primitive => primitive.actionId?.startsWith("shop.select."));
    assert.ok(offers.length > 1);
    const offer = offers[1];
    const response = waitFor(socket, message => message.type === "ui_patch" && message.requestId === 77);
    socket.send(JSON.stringify({ v: 1, type: "ui_action", requestId: 77,
      payload: { windowId: "shop.buy", revision: initial.uiRevision,
        actionId: offer.actionId, selection: offer.selection } }));
    const patch = (await response).payload;
    assert.equal(patch.baseRevision, initial.uiRevision);
    assert.equal(patch.uiRevision, initial.uiRevision + 1);
    assert.ok(Array.isArray(patch.hudWidgets));
    assert.ok(patch.windows.some(window => window.id === "shop.buy") ||
      patch.windowPatches.some(window => window.id === "shop.buy"));
    assert.ok(patch.windows.length + patch.windowPatches.length < initial.windows.length);
    const resync = waitFor(socket, message => message.type === "ui_state" && message.requestId === 78);
    socket.send(JSON.stringify({ v: 1, type: "ui_resync", requestId: 78 }));
    const full = (await resync).payload;
    assert.equal(full.uiRevision, patch.uiRevision);
    assert.ok(full.windows.length > 1);
    console.log("UI patch and full resync integration: OK");
  } finally { socket.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
