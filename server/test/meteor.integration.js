const assert = require("node:assert/strict");
const { spawn } = require("node:child_process");
const { mkdtemp, writeFile, rm } = require("node:fs/promises");
const http = require("node:http");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");
const WebSocket = require("ws");

const capabilities = ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1",
  "crafting-v1", "furnace-v1", "authoritative-position-v1", "authoritative-health-v1", "food-saturation-v1",
  "doors-v1", "dynamite-v1", "server-ui-v1"];
const position = { x: 42, y: 20, z: 30 };

function waitFor(socket, predicate, label, timeoutMs = 5000) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", onMessage); reject(new Error(`Timed out: ${label}`)); }, timeoutMs);
    function onMessage(data, binary) {
      const value = binary ? Buffer.from(data) : JSON.parse(data.toString());
      if (!predicate(value, binary)) return;
      clearTimeout(timer); socket.off("message", onMessage); resolve(value);
    }
    socket.on("message", onMessage);
  });
}

function move(sequence, containerId, direction, revision = 0xffffffff) {
  const packet = Buffer.alloc(33);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = 31;
  packet.writeUInt32LE(sequence, 4);
  packet[8] = direction === "take" ? 3 : 1;
  packet.writeUInt32LE(direction === "take" ? containerId : 0, 9);
  packet.writeUInt16LE(direction === "take" ? 0 : 5, 13);
  packet[15] = direction === "take" ? 1 : 3;
  packet.writeUInt32LE(direction === "take" ? 0 : containerId, 16);
  packet.writeUInt16LE(direction === "take" ? 5 : 0, 20);
  packet.writeUInt16LE(0, 22); // full stack
  packet.writeUInt32LE(revision, 24);
  packet.writeUInt32LE(0xffffffff, 28);
  packet[32] = 0;
  return packet;
}

function blockAction(opcode, sequence) {
  const packet = Buffer.alloc(20);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = opcode;
  packet.writeUInt32LE(sequence, 4);
  packet.writeInt32LE(position.x, 8);
  packet.writeInt32LE(position.y, 12);
  packet.writeInt32LE(position.z, 16);
  return packet;
}

async function join(port) {
  const socket = new WebSocket(`ws://127.0.0.1:${port}`);
  await new Promise((resolve, reject) => { socket.once("open", resolve); socket.once("error", reject); });
  const welcome = waitFor(socket, value => value.type === "welcome", "welcome");
  const meteor = waitFor(socket, value => value.type === "event_ui_state" &&
    value.payload.events.some(event => event.id === "meteor:meteor-test-1"), "meteor event UI state");
  socket.send(JSON.stringify({ v: 1, type: "join", payload: { capabilities,
    loadTestSpawn: { x: 42, y: 20, z: 30 } } }));
  return { socket, welcome: await welcome, meteor: await meteor };
}

async function reservePort() {
  const probe = net.createServer();
  await new Promise((resolve, reject) => { probe.once("error", reject); probe.listen(0, "127.0.0.1", resolve); });
  const port = probe.address().port;
  await new Promise(resolve => probe.close(resolve));
  return port;
}

async function ready(port) {
  return new Promise(resolve => http.get({ host: "127.0.0.1", port, path: "/internal/readyz" }, response => {
    response.resume(); response.on("end", () => resolve(response.statusCode === 200));
  }).on("error", () => resolve(false)));
}

async function main() {
  const directory = await mkdtemp(path.join(os.tmpdir(), "meteor-integration-"));
  const port = await reservePort();
  const meteorPath = path.join(directory, "meteor.json");
  await writeFile(meteorPath, JSON.stringify({ version: 1, phase: "preparing", eventId: "meteor-test-1",
    center: position, chests: [position, { x: 44, y: 20, z: 30 }],
    loot: [[{ itemId: 1805, count: 3 }], [{ itemId: 1804, count: 5 }]], endsAt: Date.now() + 60_000 }));
  const environment = { ...process.env, PORT: String(port), SURVIVAL_WORLD_REQUIRED: "0", LOAD_TEST_MODE: "1",
    METEOR_ENABLED: "1", METEOR_STATE_PATH: meteorPath, WORLD_PATH: path.join(directory, "world.json"),
    WORLD_BASE_PATH: path.join(directory, "base.json"), WORLD_ADMIN_PATH: path.join(directory, "admin.json"),
    WORLD_BASE_REGION_PATH: path.join(directory, "base-regions"), WORLD_ADMIN_REGION_PATH: path.join(directory, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(directory, "gameplay-regions"), INVENTORY_PATH: path.join(directory, "players"),
    PLAYER_STATE_PATH: path.join(directory, "player-states"), GUEST_IDENTITY_PATH: path.join(directory, "identities.json"),
    DROP_PATH: path.join(directory, "drops.json"), ITEM_JOURNAL_PATH: path.join(directory, "journal.json"),
    CLAIM_PATH: path.join(directory, "claims.json"), SPAWN_X: "42", SPAWN_Y: "20", SPAWN_Z: "30",
    SPAWN_SAFE_RADIUS: "0", SPAWN_BLOCK_PROTECTION_RADIUS: "0" };
  const server = spawn(process.execPath, [path.join(__dirname, "..", "dist", "index.js")],
    { cwd: path.join(__dirname, ".."), env: environment, stdio: ["ignore", "pipe", "pipe"] });
  const logs = [];
  server.stdout.on("data", data => logs.push(data.toString()));
  server.stderr.on("data", data => logs.push(data.toString()));
  const sockets = [];
  try {
    let running = false;
    for (let attempt = 0; attempt < 100; attempt++) {
      if (server.exitCode !== null) break;
      if (await ready(port)) { running = true; break; }
      await new Promise(resolve => setTimeout(resolve, 50));
    }
    if (!running) throw new Error(`Server not ready: ${logs.join("")}`);
    const first = await join(port); sockets.push(first.socket);
    const second = await join(port); sockets.push(second.socket);
    assert.equal(first.meteor.payload.events.length, 1);
    assert.deepEqual(first.meteor.payload.events, second.meteor.payload.events);
    assert.equal(first.meteor.payload.events[0].x, position.x);
    assert.equal(first.meteor.payload.events[0].template, "event_card_v1");
    assert.equal(first.meteor.payload.events[0].targetX, position.x);
    assert.equal(first.meteor.payload.events[0].hasTarget, true);
    assert.deepEqual(first.meteor.payload.events[0].primitives.map(value => value.kind),
      ["title", "timer", "status", "compass", "distance"]);
    assert.equal(first.meteor.payload.events[0].primitives[0].bold, true);
    assert.equal(first.meteor.payload.events[0].primitives[0].color, "#FFFFFFFF");
    const [title, timer] = first.meteor.payload.events[0].primitives;
    assert.equal(title.fontSize, timer.fontSize);
    assert.equal(title.autoSize, false);
    assert.equal(timer.autoSize, false);
    assert.equal(title.y, timer.y);
    assert.equal(timer.x - (title.x + title.width), 8);
    const open = async socket => {
      const opened = waitFor(socket, value => value.type === "container_opened", "container opened");
      socket.send(JSON.stringify({ v: 1, type: "open_container", payload: position }));
      return (await opened).payload.id;
    };
    const firstId = await open(first.socket);
    const secondId = await open(second.socket);
    assert.equal(firstId, secondId);
    const rejectedBreak = waitFor(first.socket, value => value.type === "error" && value.payload?.opcode === 22,
      "meteor chest break rejected");
    first.socket.send(blockAction(22, 1));
    await rejectedBreak;
    const rejectedDeposit = waitFor(first.socket, value => value.type === "error" && value.payload?.opcode === 31,
      "deposit rejected");
    first.socket.send(move(2, firstId, "deposit"));
    assert.equal((await rejectedDeposit).payload.code, "invalid_state");
    const observed = waitFor(second.socket, (value, binary) => binary && value[2] === 32 &&
      value[8] === 3 && value.readUInt32LE(9) === secondId && value.readUInt16LE(20) === 0,
      "shared empty chest slot");
    first.socket.send(move(3, firstId, "take"));
    await observed;
    const duplicate = waitFor(second.socket, value => value.type === "error" && value.payload?.opcode === 31,
      "second withdrawal rejected");
    second.socket.send(move(1, secondId, "take"));
    assert.equal((await duplicate).payload.code, "conflict");
    console.log("Meteor two-client shared loot, deposit rejection and finite withdrawal: OK");
  } finally {
    for (const socket of sockets) socket.terminate();
    if (server.exitCode === null) {
      server.kill();
      await new Promise(resolve => server.once("exit", resolve));
    }
    await rm(directory, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
