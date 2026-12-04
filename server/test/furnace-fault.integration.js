// Real WebSocket/server-handler regression for the durable furnace boundary.
// The server's explicit FURNACE_TEST_* seam wraps its real persistence
// participant; this test never imports a queue, journal or service directly.
const assert = require("node:assert/strict");
const WebSocket = require("ws");

const url = process.env.SERVER_URL;
const scenario = process.env.FURNACE_FAULT_SCENARIO;
const x = Number(process.env.TEST_X);
if (!url || !scenario || !Number.isInteger(x)) throw new Error("Missing furnace fault integration environment");

function join() {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(url);
    const timer = setTimeout(() => reject(new Error("join timed out")), 3000);
    socket.on("message", (data, binary) => {
      if (binary) return;
      const message = JSON.parse(data);
      if (message.type === "welcome") { clearTimeout(timer); resolve(socket); }
      if (message.type === "error") { clearTimeout(timer); reject(new Error(message.payload?.message)); }
    });
    socket.once("open", () => socket.send(JSON.stringify({ v: 1, type: "join", payload: {
      capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1"],
    } })));
  });
}
function transform(sequence) {
  const p = Buffer.alloc(45); p[0] = 0xb7; p[1] = 1; p[2] = 10; p.writeUInt32LE(sequence, 4); p.writeUInt32LE(sequence, 8);
  p.writeFloatLE(x, 12); p.writeFloatLE(20, 16); p.writeFloatLE(30, 20); p.writeFloatLE(0, 24); p.writeFloatLE(0, 28); p.writeFloatLE(0, 32);
  return p;
}
function move(sequence, sourceSlot, destinationSlot, id) {
  const p = Buffer.alloc(33, 0xff); p[0] = 0xb7; p[1] = 1; p[2] = 31; p.writeUInt32LE(sequence, 4);
  p[8] = 1; p.writeUInt32LE(0, 9); p.writeUInt16LE(sourceSlot, 13);
  p[15] = 4; p.writeUInt32LE(id, 16); p.writeUInt16LE(destinationSlot, 20); p[32] = 0;
  return p;
}
function waitJson(socket, type, timeout = 3000) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", listener); reject(new Error(`${type} timed out`)); }, timeout);
    const listener = (data, binary) => { if (!binary) { const message = JSON.parse(data); if (message.type === type) { clearTimeout(timer); socket.off("message", listener); resolve(message); } } };
    socket.on("message", listener);
  });
}
function waitSnapshot(socket, id, timeout = 3000) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", listener); reject(new Error("snapshot timed out")); }, timeout);
    const listener = (data, binary) => {
      if (!binary || data[0] !== 0xb7 || data[2] !== 32 || data.readUInt8(8) !== 4 || data.readUInt32LE(9) !== id) return;
      clearTimeout(timer); socket.off("message", listener); resolve(data);
    };
    socket.on("message", listener);
  });
}
function waitSnapshots(socket, id, count, timeout = 5000) {
  return new Promise((resolve, reject) => {
    const packets = [];
    const timer = setTimeout(() => { socket.off("message", listener); reject(new Error("snapshot sequence timed out")); }, timeout);
    const listener = (data, binary) => {
      if (!binary || data[0] !== 0xb7 || data[2] !== 32 || data.readUInt8(8) !== 4 || data.readUInt32LE(9) !== id) return;
      packets.push(data);
      if (packets.length < count) return;
      clearTimeout(timer); socket.off("message", listener); resolve(packets);
    };
    socket.on("message", listener);
  });
}
function expectNoSnapshot(socket, id, duration = 150) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", listener); resolve(); }, duration);
    const listener = (data, binary) => {
      if (binary && data[0] === 0xb7 && data[2] === 32 && data.readUInt8(8) === 4 && data.readUInt32LE(9) === id) {
        clearTimeout(timer); socket.off("message", listener); reject(new Error("queued mutation overtook durable operation"));
      }
    };
    socket.on("message", listener);
  });
}
function close(socket) { return new Promise(resolve => { socket.once("close", resolve); socket.close(); }); }

(async () => {
  const [a, b] = await Promise.all([join(), join()]);
  try {
    a.send(transform(1)); b.send(transform(2)); await new Promise(resolve => setTimeout(resolve, 60));
    const openedAPromise = waitJson(a, "container_opened");
    a.send(JSON.stringify({ v: 1, type: "open_container", payload: { x, y: 20, z: 27 } }));
    const openedA = await openedAPromise;
    const id = openedA.payload.id;
    const openedB = waitJson(b, "container_opened");
    b.send(JSON.stringify({ v: 1, type: "open_container", payload: { x, y: 20, z: 27 } })); await openedB;

    const aCommitted = waitSnapshot(a, id, 5000);
    const bCommitted = scenario === "quarantine" ? undefined : waitSnapshots(b, id, 2, 5000);
    const closedA = scenario === "quarantine" ? waitJson(a, "container_closed", 5000) : undefined;
    const closedB = scenario === "quarantine" ? waitJson(b, "container_closed", 5000) : undefined;
    a.send(move(10, 10, 0, id));
    await new Promise(resolve => setTimeout(resolve, 30));
    b.send(move(11, 11, 1, id));

    if (scenario === "delay") {
      await expectNoSnapshot(b, id);
      await aCommitted;
      await bCommitted;
    } else if (scenario === "recover") {
      await aCommitted;
      await bCommitted;
    } else if (scenario === "quarantine") {
      const [left, right] = await Promise.all([closedA, closedB]);
      assert.equal(left.payload.reason, "persistence_failed"); assert.equal(right.payload.reason, "persistence_failed");
      const rejected = waitJson(a, "error", 3000);
      a.send(JSON.stringify({ v: 1, type: "open_container", payload: { x, y: 20, z: 27 } }));
      assert.equal((await rejected).payload.code, "persistence_failed", "quarantined furnace must reject a new open");
    } else throw new Error(`unknown scenario ${scenario}`);
    console.log(`Furnace real-server ${scenario}: OK`);
  } finally { await Promise.all([close(a), close(b)]); }
})().catch(error => { console.error(error); process.exitCode = 1; });
