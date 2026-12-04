const assert = require("node:assert/strict");
const { spawn } = require("node:child_process");
const { mkdtemp, readFile, rm } = require("node:fs/promises");
const http = require("node:http");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");
const WebSocket = require("ws");
const { playerActionToken } = require("../dist/application/region-ui-v2");

const root = path.resolve(__dirname, "..");
const capabilities = ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1",
  "crafting-v1", "furnace-v1", "authoritative-position-v1", "authoritative-health-v1", "food-saturation-v1",
  "doors-v1", "dynamite-v1", "server-ui-v1", "primitive-ui-v1", "primitive-ui-v2",
  "primitive-ui-v3", "primitive-ui-v4"];

function waitFor(socket, predicate, description, timeoutMs = 4000) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => { socket.off("message", onMessage); reject(new Error(`Timed out: ${description}`)); }, timeoutMs);
    function onMessage(data, isBinary) {
      const message = isBinary ? Buffer.from(data) : JSON.parse(data.toString());
      if (!predicate(message, isBinary)) return;
      clearTimeout(timeout);
      socket.off("message", onMessage);
      resolve(message);
    }
    socket.on("message", onMessage);
  });
}

function packet(opcode, sequence, x, y, z, voxel) {
  const result = Buffer.alloc(voxel === undefined ? 20 : 22);
  result[0] = 0xb7; result[1] = 1; result[2] = opcode;
  result.writeUInt32LE(sequence, 4);
  result.writeInt32LE(x, 8); result.writeInt32LE(y, 12); result.writeInt32LE(z, 16);
  if (voxel !== undefined) result.writeUInt16LE(voxel, 20);
  return result;
}

function select(sequence, slot) {
  const result = Buffer.alloc(9);
  result[0] = 0xb7; result[1] = 1; result[2] = 29;
  result.writeUInt32LE(sequence, 4); result[8] = slot;
  return result;
}

function move(sequence, x, y, z) {
  const result = Buffer.alloc(45);
  result[0] = 0xb7; result[1] = 1; result[2] = 10;
  result.writeUInt32LE(sequence, 4); result.writeUInt32LE(sequence, 8);
  result.writeFloatLE(x, 12); result.writeFloatLE(y, 16); result.writeFloatLE(z, 20);
  return result;
}

function useDynamite(sequence, x, y, z) { return packet(46, sequence, x, y, z); }

function containerMove(sequence, containerId) {
  const result = Buffer.alloc(33, 0xff);
  result[0] = 0xb7; result[1] = 1; result[2] = 31;
  result.writeUInt32LE(sequence, 4);
  result[8] = 1; result.writeUInt32LE(0, 9); result.writeUInt16LE(1, 13);
  result[15] = 3; result.writeUInt32LE(containerId, 16); result.writeUInt16LE(0, 20);
  result[32] = 0;
  return result;
}

async function join(url) {
  const socket = new WebSocket(url);
  await new Promise((resolve, reject) => { socket.once("open", resolve); socket.once("error", reject); });
  const welcome = waitFor(socket, message => message.type === "welcome", "welcome");
  const manifest = waitFor(socket, message => message.type === "ui_manifest", "UI manifest");
  socket.send(JSON.stringify({ v: 1, type: "join", payload: { capabilities } }));
  const message = await welcome;
  const initialUi = await manifest;
  socket.send(JSON.stringify({ v: 1, type: "gameplay_ready", payload: {} }));
  return { socket, playerId: message.payload.playerId, nickname: message.payload.nickname, ui: initialUi.payload };
}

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

function ready(port) {
  return new Promise(resolve => {
    http.get({ host: "127.0.0.1", port, path: "/internal/readyz" }, response => {
      response.resume(); response.on("end", () => resolve(response.statusCode === 200));
    }).on("error", () => resolve(false));
  });
}

(async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "claim-integration-"));
  const port = await reservePort();
  const claimPath = path.join(directory, "claims.json");
  const environment = { ...process.env, PORT: String(port), WORLD_PATH: path.join(directory, "world.json"),
    WORLD_BASE_PATH: path.join(directory, "base.json"), WORLD_ADMIN_PATH: path.join(directory, "admin.json"),
    WORLD_BASE_REGION_PATH: path.join(directory, "base-regions"), WORLD_ADMIN_REGION_PATH: path.join(directory, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(directory, "gameplay-regions"), INVENTORY_PATH: path.join(directory, "players"),
    PLAYER_STATE_PATH: path.join(directory, "player-states"), GUEST_IDENTITY_PATH: path.join(directory, "identities.json"),
    DROP_PATH: path.join(directory, "drops.json"), ITEM_JOURNAL_PATH: path.join(directory, "journal.json"),
    CLAIM_PATH: claimPath, STARTER_ITEMS: "1802:1,2:8,17:1,49:1,50:1,1104:1", PRICE_REGION_CORE_GOLD: "3",
    SPAWN_X: "42", SPAWN_Y: "20", SPAWN_Z: "30",
    SPAWN_SAFE_RADIUS: "0", SPAWN_BUILD_PROTECTION_RADIUS: "0", CLAIM_EXCLUSION_RADIUS: "0", LOAD_TEST_MODE: "1",
    SURVIVAL_WORLD_REQUIRED: "0" };
  const server = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
  const output = [];
  server.stdout.on("data", data => output.push(data.toString()));
  server.stderr.on("data", data => output.push(data.toString()));
  const sockets = [];
  try {
    let running = false;
    for (let attempt = 0; attempt < 100; attempt++) {
      if (server.exitCode !== null) break;
      if (await ready(port)) { running = true; break; }
      await new Promise(resolve => setTimeout(resolve, 50));
    }
    if (!running) throw new Error(`Server did not become ready: ${output.join("")}`);
    const owner = await join(`ws://127.0.0.1:${port}`); sockets.push(owner.socket);
    const directoryUpdate = waitFor(owner.socket, message => message.type === "ui_state" &&
      message.payload?.uiRevision > owner.ui.uiRevision, "player directory update");
    const visitor = await join(`ws://127.0.0.1:${port}`); sockets.push(visitor.socket);
    owner.ui = (await directoryUpdate).payload;

    // A claim now requires a shop-tagged Core, so earn the fixture's three coins and buy Gold.
    const sold = waitFor(owner.socket, message => message.type === "ui_state" && message.payload?.coins === 3, "coal sale");
    owner.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
      windowId: "shop.sell", revision: owner.ui.uiRevision, actionId: "primary", selection: "coal",
    } }));
    const saleState = await sold;
    await new Promise(resolve => setTimeout(resolve, 110));
    const bought = waitFor(owner.socket, message => message.type === "ui_state" && message.payload?.coins === 0, "Gold Core purchase");
    owner.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
      windowId: "shop.buy", revision: saleState.payload.uiRevision, actionId: "primary", selection: "region_core_gold",
    } }));
    await bought;

    const placedCore = waitFor(owner.socket, (message, binary) => binary && message[2] === 30, "core inventory update");
    const regionUi = waitFor(owner.socket, message => message.type === "ui_state" &&
      message.payload?.windows?.find(value => value.id === "server.regions")?.primitives
        ?.some(value => value.id === "list.region.0"), "new region UI");
    owner.socket.send(packet(25, 1, 45, 20, 30, 47));
    await placedCore;
    let currentUi = (await regionUi).payload;
    const persisted = JSON.parse(await readFile(claimPath, "utf8"));
    assert.equal(persisted.claims.length, 1);
    assert.equal(persisted.claims[0].ownerId, owner.playerId);
    assert.deepEqual(persisted.claims[0].center, { x: 45, y: 20, z: 30 });

    async function uiAction(windowId, actionId, selection = "") {
      const next = waitFor(owner.socket, message => message.type === "ui_state" &&
        message.payload?.uiRevision > currentUi.uiRevision, `${actionId} UI state`);
      owner.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
        windowId, revision: currentUi.uiRevision, actionId, selection,
      } }));
      currentUi = (await next).payload;
      await new Promise(resolve => setTimeout(resolve, 170));
      return currentUi;
    }
    await uiAction("server.regions", "regions.open.0", "45,20,30");
    assert.equal(currentUi.openWindowId, "server.region.details");
    await uiAction("server.region.add", "regions.search", visitor.nickname.slice(0, 4));
    const candidate = currentUi.windows.find(value => value.id === "server.region.add").primitives
      .find(value => value.selection === playerActionToken(visitor.playerId));
    assert.ok(candidate);
    await uiAction("server.region.add", candidate.actionId, candidate.selection);
    assert.equal(currentUi.windows.find(value => value.id === "server.region.add").modalPrimitives.length, 4);
    await uiAction("server.region.add", "regions.confirmAdd");
    assert.deepEqual(JSON.parse(await readFile(claimPath, "utf8")).claims[0].memberIds, [visitor.playerId]);
    const remove = currentUi.windows.find(value => value.id === "server.region.details").primitives
      .find(value => value.selection === playerActionToken(visitor.playerId));
    await uiAction("server.region.details", remove.actionId, remove.selection);
    assert.equal(currentUi.windows.find(value => value.id === "server.region.details").modalPrimitives.length, 4);
    await uiAction("server.region.details", "regions.confirmRemove");
    assert.deepEqual(JSON.parse(await readFile(claimPath, "utf8")).claims[0].memberIds, []);

    owner.socket.send(select(2, 2));
    await new Promise(resolve => setTimeout(resolve, 25));
    const placedChest = waitFor(owner.socket, (message, binary) => binary && message[2] === 30, "chest inventory update");
    owner.socket.send(packet(25, 3, 44, 20, 30, 17));
    await placedChest;
    owner.socket.send(select(4, 3));
    await new Promise(resolve => setTimeout(resolve, 25));
    const placedDoor = waitFor(owner.socket, (message, binary) => binary && message[2] === 30, "door inventory update");
    owner.socket.send(packet(25, 5, 43, 20, 30, 49));
    await placedDoor;
    const deniedDoor = waitFor(visitor.socket, message => message.type === "error" &&
      message.payload?.code === "out_of_range", "visitor door-use denial");
    visitor.socket.send(JSON.stringify({ v: 1, type: "use_door", payload: { x: 43, y: 20, z: 30 } }));
    await deniedDoor;
    const deniedOpen = waitFor(visitor.socket, message => message.type === "error" && message.payload?.code === "out_of_range", "visitor chest-open denial");
    visitor.socket.send(JSON.stringify({ v: 1, type: "open_container", payload: { x: 44, y: 20, z: 30 } }));
    await deniedOpen;

    visitor.socket.send(select(2, 1));
    const deniedPlace = waitFor(visitor.socket, (message, binary) => !binary && message.type === "error" && message.payload?.opcode === 25, "visitor placement denial");
    visitor.socket.send(packet(25, 3, 46, 20, 30, 2));
    await deniedPlace;

    const added = waitFor(owner.socket, message => message.type === "claim_member_changed", "member added");
    owner.socket.send(JSON.stringify({ v: 1, type: "chat", payload: { text: `/claim add ${visitor.playerId}` } }));
    await added;
    const memberDoor = waitFor(visitor.socket, message => message.type === "door_used", "member door use");
    visitor.socket.send(JSON.stringify({ v: 1, type: "use_door", payload: { x: 43, y: 21, z: 30 } }));
    await memberDoor;
    const memberOpen = waitFor(visitor.socket, message => message.type === "container_opened", "member chest open");
    const chestUi = waitFor(visitor.socket, message => message.type === "ui_state" &&
      message.payload?.openWindowId === "server.chest", "server chest UI");
    visitor.socket.send(JSON.stringify({ v: 1, type: "open_container", payload: { x: 44, y: 20, z: 30 } }));
    const openMessage = await memberOpen;
    const chestState = (await chestUi).payload;
    const chestWindow = chestState.windows.find(window => window.id === "server.chest");
    assert.ok(chestWindow);
    assert.equal(chestWindow.width, 1240);
    assert.equal(chestWindow.height, 550);
    assert.equal(chestWindow.primitives.filter(primitive => primitive.kind === "item_slot" &&
      primitive.containerKind === "chest" && primitive.containerId === openMessage.payload.id).length, 18);
    await new Promise(resolve => setTimeout(resolve, 25));
    const memberPlace = waitFor(visitor.socket, (message, binary) => binary && message[2] === 30, "member inventory update");
    visitor.socket.send(packet(25, 4, 46, 20, 30, 2));
    await memberPlace;

    await new Promise(resolve => setTimeout(resolve, 25));
    const deniedCore = waitFor(visitor.socket, (message, binary) => !binary && message.type === "error" &&
      message.payload?.opcode === 22 && message.payload?.code === "out_of_range", "member core-break denial");
    visitor.socket.send(packet(22, 5, 45, 20, 30));
    await deniedCore;

    await new Promise(resolve => setTimeout(resolve, 360));
    const removed = waitFor(owner.socket, message => message.type === "claim_member_changed" && message.payload?.action === "remove", "member removed");
    owner.socket.send(JSON.stringify({ v: 1, type: "chat", payload: { text: `/claim remove ${visitor.playerId}` } }));
    await removed;
    const deniedMove = waitFor(visitor.socket, message => message.type === "error" && message.payload?.opcode === 31,
      "revoked container transfer");
    visitor.socket.send(containerMove(8, openMessage.payload.id));
    await deniedMove;
    const closedChest = waitFor(visitor.socket, message => message.type === "container_closed" &&
      message.payload?.containerId === openMessage.payload.id, "chest closed");
    const closedUi = waitFor(visitor.socket, message => message.type === "ui_state" &&
      !message.payload?.windows.some(window => window.id === "server.chest"), "chest UI removed");
    visitor.socket.send(JSON.stringify({ v: 1, type: "close_container", payload: { id: openMessage.payload.id } }));
    await closedChest;
    await closedUi;
    const deniedAfterRemoval = waitFor(visitor.socket, message => message.type === "error" && message.payload?.code === "out_of_range", "revoked chest access");
    visitor.socket.send(JSON.stringify({ v: 1, type: "open_container", payload: { x: 44, y: 20, z: 30 } }));
    await deniedAfterRemoval;

    owner.socket.send(move(6, 42, 20, 27)); // approach Core from beside the chest/door line of sight
    await new Promise(resolve => setTimeout(resolve, 120));
    owner.socket.send(select(7, 5));
    await new Promise(resolve => setTimeout(resolve, 25));
    owner.socket.send(packet(22, 8, 45, 20, 30));
    await new Promise(resolve => setTimeout(resolve, 5300));
    owner.socket.send(packet(24, 9, 45, 20, 30));
    for (let attempt = 0; attempt < 50; attempt++) {
      if (JSON.parse(await readFile(claimPath, "utf8")).claims.length === 0) break;
      await new Promise(resolve => setTimeout(resolve, 50));
    }
    assert.equal(JSON.parse(await readFile(claimPath, "utf8")).claims.length, 0);
    owner.socket.send(select(10, 4));
    await new Promise(resolve => setTimeout(resolve, 25));
    const spawnedDynamite = waitFor(owner.socket, message => message.type === "dynamite_state", "dynamite spawn");
    owner.socket.send(useDynamite(11, 44, 21, 30));
    const dynamite = await spawnedDynamite;
    assert.ok(dynamite.payload.dynamiteId > 0);
    assert.equal(dynamite.payload.positionX, 44.5);
    assert.equal(dynamite.payload.positionY, 21.5);
    const explodedDynamite = waitFor(owner.socket, message => message.type === "dynamite_exploded" &&
      message.payload?.dynamiteId === dynamite.payload.dynamiteId, "dynamite explosion", 5000);
    await explodedDynamite;
    console.log("Claim and door permissions, owner removal and placed dynamite over WebSocket: OK");
  } catch (error) {
    console.error(output.join(""));
    throw error;
  } finally {
    for (const socket of sockets) socket.close();
    const stopped = new Promise(resolve => server.once("exit", resolve));
    server.kill("SIGTERM");
    let stopTimer;
    await Promise.race([stopped, new Promise(resolve => { stopTimer = setTimeout(resolve, 5000); })]);
    clearTimeout(stopTimer);
    await rm(directory, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
