const WebSocket = require("ws");

const scenario = process.argv[2] ?? "movement-distributed";
const clientCount = Number.parseInt(process.argv[3] ?? "200", 10);
const durationSeconds = Number.parseInt(process.argv[4] ?? "20", 10);
const actionsPerClient = Number.parseInt(process.env.PERF_ACTIONS_PER_CLIENT ?? "8", 10);
const drainSeconds = Number(process.env.PERF_DRAIN_SECONDS ?? 0);
const serverUrl = process.env.SERVER_URL ?? "ws://localhost:3001";
const runId = Date.now().toString(36);
const isDense = scenario.endsWith("dense") && !scenario.endsWith("distributed");
const isDrop = scenario.startsWith("drops-");
const isMovement = scenario.startsWith("movement-");
const isPlacement = scenario.startsWith("placements-");
const isLegacy = ["distributed", "dense", "loot-drop", "loot-cleanup"].includes(scenario);
if ((!isDrop && !isMovement && !isPlacement && !isLegacy) || !Number.isInteger(clientCount) || clientCount < 1 ||
    clientCount > 200 || !Number.isInteger(durationSeconds) || durationSeconds < 1 || durationSeconds > 300 ||
    !Number.isInteger(drainSeconds) || drainSeconds < 0 || drainSeconds > 60 ||
    !Number.isInteger(actionsPerClient) || actionsPerClient < 1 || actionsPerClient > 64 ||
    (isPlacement && actionsPerClient > 8))
  throw new Error("scenario must be movement-{dense,distributed} or drops-{dense,distributed}; clients 1..200; seconds 1..300");
const stats = {
  sentBytes: 0, receivedBytes: 0, sentPackets: 0, receivedPackets: 0,
  batches: 0, states: 0, blockChanges: 0, dropSpawned: 0, dropRemoved: 0,
  dropMotionBatches: 0, dropChangeBatches: 0,
  inventoryUpdates: 0, dropRequests: 0, dropAccepted: 0, placeRequests: 0, placeAccepted: 0,
  lootBreakAttempts: 0, errors: 0, errorsByMessage: {},
};

function packet(opcode, sequence, payloadSize) {
  const value = Buffer.alloc(8 + payloadSize);
  value[0] = 0xb7; value[1] = 1; value[2] = opcode; value.writeUInt32LE(sequence >>> 0, 4);
  return value;
}

class Bot {
  constructor(index) {
    this.index = index; this.sequence = 0; this.tick = 0; this.phase = 0; this.placeIndex = 0;
    if (isDense || scenario === "dense") {
      this.x = 200 + index % 20 * 2; this.z = 200 + Math.floor(index / 20) * 2;
    } else {
      this.x = (2 + index % 20 * 4) * 16 + 2; this.z = (2 + Math.floor(index / 20) * 8) * 16 + 2;
    }
    this.y = (isDrop || scenario === "loot-drop" || scenario === "loot-cleanup") ? 100 : 20;
    this.blockX = Math.floor(this.x); this.blockZ = Math.floor(this.z) + 2;
  }
  send(value) { if (this.socket.readyState !== WebSocket.OPEN) return; stats.sentBytes += value.length; stats.sentPackets++; this.socket.send(value); }
  transform() {
    const value = packet(10, ++this.sequence, 37); const o = 8; this.tick++;
    value.writeUInt32LE(this.tick, o); value.writeFloatLE(this.x + Math.sin(this.tick * 0.2) * 0.4, o + 4);
    value.writeFloatLE(this.y, o + 8); value.writeFloatLE(this.z + Math.cos(this.tick * 0.2) * 0.4, o + 12);
    value.writeFloatLE(0.1, o + 16); value.writeFloatLE(0, o + 20); value.writeFloatLE(0.1, o + 24);
    value.writeFloatLE((this.tick * 2) % 360, o + 28); value.writeFloatLE(0, o + 32); value[o + 36] = 0; this.send(value);
  }
  blockPosition(opcode) {
    const value = packet(opcode, ++this.sequence, 12); value.writeInt32LE(this.blockX, 8); value.writeInt32LE(this.y, 12); value.writeInt32LE(this.blockZ, 16); this.send(value);
  }
  place() {
    const value = packet(25, ++this.sequence, 14);
    const placeNumber = this.placeIndex++;
    value.writeInt32LE(isPlacement ? this.blockX - 1 + placeNumber % 4 : this.blockX, 8);
    value.writeInt32LE(isPlacement ? this.y + 3 + this.index % 3 : this.y, 12);
    value.writeInt32LE(isPlacement ? this.blockZ + Math.floor(placeNumber / 4) : this.blockZ, 16);
    value.writeUInt16LE(scenario === "loot-drop" ? 5 : 2, 20);
    if (isPlacement) stats.placeRequests++;
    this.send(value);
  }
  dropSelected() { const value = packet(39, ++this.sequence, 1); value[8] = 0; stats.dropRequests++; this.send(value); }
  lootDropCycle() {
    this.place();
    setTimeout(() => this.blockPosition(22), 100);
    setTimeout(() => { this.blockPosition(24); stats.lootBreakAttempts++; }, 1800);
    setTimeout(() => this.dropSelected(), 450);
  }
  chunkRequest() {
    const value = packet(26, ++this.sequence, 12); value.writeInt32LE(Math.floor(this.x / 16), 8);
    value.writeInt32LE(Math.floor(this.z / 16), 12); value.writeUInt32LE(1, 16); this.send(value);
  }
  async connect() {
    await new Promise((resolve, reject) => {
      this.socket = new WebSocket(serverUrl);
      const fail = error => { clearTimeout(timeout); reject(error); };
      const timeout = setTimeout(() => fail(new Error(`Bot ${this.index} welcome timeout`)), 60_000);
      const closed = code => fail(new Error(`Bot ${this.index} closed before welcome (${code})`));
      this.socket.once("error", fail);
      this.socket.once("close", closed);
      this.socket.once("open", () => this.socket.send(JSON.stringify({
        v: 1, type: "join", payload: {
          guestId: `load-${scenario}-${runId}-${this.index}`,
          // The server accepts this synthetic anchor only with LOAD_TEST_MODE=1.
          // It lets a bot test distant/dense replication without emulating minutes of walking.
          loadTestSpawn: { x: this.x, y: this.y, z: this.z },
          capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "furnace-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1", "drop-motion-v1", "drop-change-batch-v1"],
        },
      })));
      this.socket.on("message", (data, binary) => {
        stats.receivedBytes += data.length; stats.receivedPackets++;
        if (!binary) {
          const message = JSON.parse(data);
          if (message.type === "welcome") {
            clearTimeout(timeout); this.socket.off("close", closed); this.socket.off("error", fail); resolve();
          }
          else if (message.type === "error") { stats.errors++; const text = message.payload?.message ?? "unknown"; stats.errorsByMessage[text] = (stats.errorsByMessage[text] ?? 0) + 1; }
          return;
        }
        if (data[2] === 13) { stats.batches++; stats.states += data.readUInt16LE(8); }
        else if (data[2] === 20) stats.blockChanges++;
        else if (data[2] === 28) stats.blockChanges += data.readUInt16LE(8);
        else if (data[2] === 30) {
          stats.inventoryUpdates++;
          if ((isDrop || isPlacement) && data.length >= 23 && data[8] === 1 && data.readUInt16LE(17) === 0) {
            const nextCount = data.readUInt16LE(21);
            if (this.slot0Count !== undefined && nextCount < this.slot0Count) {
              if (isDrop) stats.dropAccepted += this.slot0Count - nextCount;
              if (isPlacement) stats.placeAccepted += this.slot0Count - nextCount;
            }
            this.slot0Count = nextCount;
          }
        } else if (data[2] === 32 && data.length >= 24 && data[8] === 1)
          this.slot0Count = data.readUInt16LE(22);
        else if (data[2] === 37) stats.dropSpawned++;
        else if (data[2] === 38) stats.dropRemoved++;
        else if (data[2] === 47) stats.dropMotionBatches++;
        else if (data[2] === 48 && data.length >= 10) {
          stats.dropChangeBatches++;
          const count = data.readUInt16LE(8);
          let at = 10;
          for (let index = 0; index < count; index++) {
            if (at + 5 > data.length) break;
            const spawn = data[at] === 1;
            at += spawn ? 34 : 5;
            if (at > data.length) break;
            if (spawn) stats.dropSpawned++;
            else stats.dropRemoved++;
          }
        }
      });
    });
    this.transform(); this.chunkRequest();
  }
  startWorkload() {
    this.moveTimer = setInterval(() => this.transform(), 100);
    if (isMovement) return;
    if (isDrop) {
      // Repeated one-item throws per player expose spawn merging, motion, pickup,
      // visibility and correction traffic without exhausting the starter stack.
      let throws = 0;
      this.actionTimer = setInterval(() => {
        if (++throws <= actionsPerClient) this.dropSelected();
        else { clearInterval(this.actionTimer); this.actionTimer = undefined; }
      }, Math.max(250, Math.floor(durationSeconds * 1000 / (actionsPerClient + 1))));
      return;
    }
    if (isPlacement) {
      let places = 0;
      this.actionTimer = setInterval(() => {
        if (++places <= actionsPerClient) this.place();
        else { clearInterval(this.actionTimer); this.actionTimer = undefined; }
      }, Math.max(250, Math.floor(durationSeconds * 1000 / (actionsPerClient + 1))));
      return;
    }
    if (scenario === "loot-cleanup") {
      setTimeout(() => this.blockPosition(22), 100);
      setTimeout(() => { this.blockPosition(24); stats.lootBreakAttempts++; }, 1800);
      this.actionTimer = undefined;
    } else this.actionTimer = scenario === "loot-drop"
      ? setInterval(() => this.lootDropCycle(), 3000)
      : setInterval(() => {
        if (this.phase++ % 2 === 0) this.place();
        else { this.blockPosition(22); setTimeout(() => this.blockPosition(24), 120); }
      }, 500);
  }
  stopWorkload() { clearInterval(this.moveTimer); clearInterval(this.actionTimer); }
  close() { this.stopWorkload();
    if (this.socket.readyState === WebSocket.CONNECTING) this.socket.terminate();
    else if (this.socket.readyState === WebSocket.OPEN) this.socket.close(); }
}

(async () => {
  const bots = Array.from({ length: clientCount }, (_, index) => new Bot(index));
  const started = Date.now();
  try {
    const batchSize = Math.max(1, Math.min(200, Number(process.env.PERF_CONNECT_BATCH ?? 20)));
    for (let index = 0; index < bots.length; index += batchSize) {
      await Promise.all(bots.slice(index, index + batchSize).map(bot => bot.connect()));
      if (index + batchSize < bots.length) await new Promise(resolve => setTimeout(resolve, 100));
    }
  }
  catch (error) { bots.forEach(bot => { if (bot.socket) bot.close(); }); throw error; }
  const connectedAt = Date.now();
  for (const key of Object.keys(stats)) if (typeof stats[key] === "number") stats[key] = 0;
  stats.errorsByMessage = {};
  bots.forEach(bot => bot.startWorkload());
  await new Promise(resolve => setTimeout(resolve, durationSeconds * 1000));
  bots.forEach(bot => bot.stopWorkload());
  const workloadSeconds = (Date.now() - connectedAt) / 1000;
  const acknowledgedAtWorkloadEnd = isPlacement ? stats.placeAccepted : stats.dropAccepted;
  if (drainSeconds > 0) await new Promise(resolve => setTimeout(resolve, drainSeconds * 1000));
  bots.forEach(bot => bot.close());
  const activeSeconds = (Date.now() - connectedAt) / 1000;
  console.log(JSON.stringify({ scenario, clients: clientCount, actionsPerClient,
    connectSeconds: (connectedAt - started) / 1000,
    workloadSeconds, drainSeconds, acknowledgedAtWorkloadEnd, activeSeconds, ...stats,
    sentMbps: stats.sentBytes * 8 / activeSeconds / 1e6, receivedMbps: stats.receivedBytes * 8 / activeSeconds / 1e6,
    statesPerSecond: stats.states / activeSeconds, blockChangesPerSecond: stats.blockChanges / activeSeconds,
    dropsPerSecond: stats.dropSpawned / activeSeconds, inventoryUpdatesPerSecond: stats.inventoryUpdates / activeSeconds }, null, 2));
})().catch(error => { console.error(error); process.exitCode = 1; });
