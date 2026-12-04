const assert = require("node:assert/strict");
const { spawn } = require("node:child_process");
const { createHash } = require("node:crypto");
const { mkdir, mkdtemp, rm, writeFile } = require("node:fs/promises");
const http = require("node:http");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");
const WebSocket = require("ws");

const root = path.resolve(__dirname, "..");

function reservePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once("error", reject);
    probe.listen(0, "127.0.0.1", () => {
      const address = probe.address();
      probe.close(error => error ? reject(error) : resolve(address.port));
    });
  });
}

function jsonGet(port, requestPath) {
  return new Promise((resolve, reject) => {
    const request = http.get({ host: "127.0.0.1", port, path: requestPath }, response => {
      let body = "";
      response.on("data", chunk => { body += chunk; });
      response.once("end", () => resolve({ code: response.statusCode, body: JSON.parse(body) }));
    });
    request.once("error", reject);
  });
}
const status = port => jsonGet(port, "/internal/readyz");

function waitForListening(child, output) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error(`Server did not listen\n${output.join("")}`)), 10_000);
    child.stdout.on("data", data => {
      const text = data.toString(); output.push(text);
      if (text.includes("WebSocket server listening")) { clearTimeout(timeout); resolve(); }
    });
    child.stderr.on("data", data => output.push(data.toString()));
    child.once("exit", code => { clearTimeout(timeout); reject(new Error(`Server exited before listening: ${code}\n${output.join("")}`)); });
  });
}

function stop(child) {
  if (child.exitCode !== null) return Promise.resolve();
  return new Promise(resolve => { child.once("exit", resolve); child.kill("SIGTERM"); });
}

function rejectedJoin(port) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(`ws://127.0.0.1:${port}`);
    const timeout = setTimeout(() => { socket.terminate(); reject(new Error("Timed out waiting for rejected join")); }, 2_000);
    socket.once("open", () => socket.send(JSON.stringify({ v: 1, type: "join", payload: {} })));
    socket.on("message", data => {
      const message = JSON.parse(data.toString());
      if (message.type !== "error") return;
      clearTimeout(timeout); socket.close(); resolve(message);
    });
    socket.once("error", error => { clearTimeout(timeout); reject(error); });
  });
}

function validPackage() {
  const encoded = Buffer.alloc(8);
  encoded.writeUInt16LE(1, 0); encoded.writeUInt16LE(2, 2);
  encoded.writeUInt16LE(32_767, 4); encoded.writeUInt16LE(0, 6);
  return JSON.stringify({
    schemaVersion: 1, worldId: "readiness-integration", worldName: "Readiness integration", seed: 42,
    generatorVersion: 1, blockRegistryVersion: 1,
    size: { chunksX: 1, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 }, spawn: [0, 1, 0],
    chunks: [{ x: 0, z: 0, encoding: "ushort-rle-base64", checksum: createHash("sha256").update(encoded).digest("hex"), data: encoded.toString("base64") }],
  });
}

async function launch(directory, port, baseContent, displaysContent) {
  await mkdir(directory, { recursive: true });
  const base = path.join(directory, "base-world.json");
  if (baseContent !== undefined) await writeFile(base, baseContent);
  if (displaysContent !== undefined) await writeFile(path.join(directory, "world-displays.json"), displaysContent);
  const environment = {
    ...process.env, PORT: String(port), SURVIVAL_WORLD_REQUIRED: "1",
    SPAWN_X: "0", SPAWN_Y: "1", SPAWN_Z: "0",
    WORLD_MIN_X: "0", WORLD_MAX_X: "16", WORLD_MIN_Z: "0", WORLD_MAX_Z: "16",
    WORLD_PATH: path.join(directory, "world.json"), WORLD_BASE_PATH: base,
    WORLD_BASE_REGION_PATH: path.join(directory, "base-regions"), WORLD_ADMIN_PATH: path.join(directory, "admin.json"),
    WORLD_ADMIN_REGION_PATH: path.join(directory, "admin-regions"), WORLD_GAMEPLAY_REGION_PATH: path.join(directory, "gameplay-regions"),
    INVENTORY_PATH: path.join(directory, "players"), PLAYER_STATE_PATH: path.join(directory, "player-states"),
    GUEST_IDENTITY_PATH: path.join(directory, "identities.json"), DROP_PATH: path.join(directory, "drops.json"),
    ITEM_JOURNAL_PATH: path.join(directory, "journal.json"),
  };
  const output = [];
  const child = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
  await waitForListening(child, output);
  return { child, output };
}

function requestDisplayChunk(port, supportsDisplays) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(`ws://127.0.0.1:${port}`);
    const received = [];
    const timeout = setTimeout(() => { socket.terminate(); reject(new Error("Display chunk timeout")); }, 5000);
    function done() {
      clearTimeout(timeout);
      socket.close();
      resolve(received);
    }
    socket.once("error", error => { clearTimeout(timeout); reject(error); });
    socket.once("open", () => socket.send(JSON.stringify({ v: 1, type: "join", payload: {
      capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1",
        "crafting-v1", "furnace-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1",
        "dynamite-v1", "server-ui-v1", ...(supportsDisplays ? ["world-displays-v1"] : [])],
    } })));
    socket.on("message", (data, isBinary) => {
      if (isBinary) {
        if (data[2] !== 21) return;
        received.push("chunk");
        if (!supportsDisplays) setTimeout(done, 150);
        return;
      }
      const message = JSON.parse(data.toString());
      if (message.type === "error") { clearTimeout(timeout); socket.close(); reject(new Error(message.payload?.message)); return; }
      if (message.type === "welcome") {
        const packet = Buffer.alloc(20);
        packet[0] = 0xb7; packet[1] = 1; packet[2] = 26;
        packet.writeUInt32LE(1, 4); packet.writeInt32LE(0, 8); packet.writeInt32LE(0, 12);
        packet.writeUInt32LE(7, 16); socket.send(packet);
      }
      if (message.type === "world_display_snapshot") {
        received.push(message);
        if (supportsDisplays) done();
      }
    });
  });
}

(async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "minecraft-readiness-integration-"));
  let child;
  try {
    let port = await reservePort();
    ({ child } = await launch(path.join(directory, "missing"), port));
    const missing = await status(port);
    assert.equal(missing.code, 503); assert.match(missing.body.reason, /Required base world is missing/);
    const join = await rejectedJoin(port);
    assert.equal(join.payload.code, "initialization_failed");
    await stop(child); child = undefined;

    port = await reservePort();
    ({ child } = await launch(path.join(directory, "invalid"), port, "{bad json"));
    const invalid = await status(port);
    assert.equal(invalid.code, 503); assert.equal(invalid.body.status, "initialization_failed");
    await stop(child); child = undefined;

    port = await reservePort();
    const displays = JSON.stringify({ version: 1, displays: [{
      id: "spawn:test", position: { x: 1, y: 72, z: 1 }, width: 4, height: 2,
      orientation: { mode: "billboard" }, backgroundColor: "#00000080", texts: [],
    }] });
    ({ child } = await launch(path.join(directory, "valid"), port, validPackage(), displays));
    const valid = await status(port);
    assert.equal(valid.code, 200); assert.equal(valid.body.status, "ready");
    const zones = await jsonGet(port, "/world-zones");
    assert.equal(zones.code, 200);
    assert.equal(zones.body.version, 3);
    assert.equal(zones.body.shape, "square");
    assert.deepEqual({ x: zones.body.centerX, z: zones.body.centerZ }, { x: 8, z: 8 });
    assert.deepEqual({ x: zones.body.playerSpawnX, z: zones.body.playerSpawnZ }, { x: 0, z: 0 });
    const displayMessages = await requestDisplayChunk(port, true);
    assert.equal(displayMessages[0], "chunk");
    assert.equal(displayMessages[1].payload.generation, 7);
    assert.equal(displayMessages[1].payload.displays[0].id, "spawn:test");
    assert.deepEqual(await requestDisplayChunk(port, false), ["chunk"]);
    console.log("Required-world HTTP readiness and join blocking: OK");
  } finally {
    if (child !== undefined) await stop(child);
    await rm(directory, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
