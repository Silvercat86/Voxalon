const WebSocket = require("ws");

const BINARY_MAGIC = 0xb7;
const PROTOCOL_VERSION = 1;
const PLAYER_TRANSFORM_OPCODE = 10;
const TRANSFORM_PACKET_SIZE = 45;

function readArgument(name, fallback) {
  const prefix = `--${name}=`;
  const argument = process.argv.slice(2).find((value) => value.startsWith(prefix));
  return argument ? argument.slice(prefix.length) : fallback;
}

const serverUrl = readArgument("url", process.env.SERVER_URL || "ws://localhost:3000");
const botCount = Math.max(1, Number.parseInt(readArgument("count", "2"), 10));
const sendRate = Math.max(1, Number.parseInt(readArgument("rate", "15"), 10));
const spawnX = Number.parseFloat(readArgument("x", "20"));
const spawnY = Number.parseFloat(readArgument("y", "90"));
const spawnZ = Number.parseFloat(readArgument("z", "20"));
const equipTestArmor = readArgument("armor", "diamond") !== "none";
const breakingMode = readArgument("breaking", "0") === "1";

function createTransformPacket(sequence, clientTick, state) {
  const packet = Buffer.allocUnsafe(TRANSFORM_PACKET_SIZE);
  packet.writeUInt8(BINARY_MAGIC, 0);
  packet.writeUInt8(PROTOCOL_VERSION, 1);
  packet.writeUInt8(PLAYER_TRANSFORM_OPCODE, 2);
  packet.writeUInt8(0, 3);
  packet.writeUInt32LE(sequence, 4);
  packet.writeUInt32LE(clientTick, 8);
  packet.writeFloatLE(state.x, 12);
  packet.writeFloatLE(state.y, 16);
  packet.writeFloatLE(state.z, 20);
  packet.writeFloatLE(state.velocityX, 24);
  packet.writeFloatLE(state.velocityY, 28);
  packet.writeFloatLE(state.velocityZ, 32);
  packet.writeFloatLE(state.yaw, 36);
  packet.writeFloatLE(state.pitch, 40);
  packet.writeUInt8(state.flags, 44);
  return packet;
}

function createContainerMovePacket(sequence, inventorySlot, equipmentSlot) {
  const packet = Buffer.alloc(24);
  packet[0] = BINARY_MAGIC; packet[1] = PROTOCOL_VERSION; packet[2] = 31;
  packet.writeUInt32LE(sequence, 4);
  packet[8] = 1; packet.writeUInt32LE(0, 9); packet.writeUInt16LE(inventorySlot, 13);
  packet[15] = 2; packet.writeUInt32LE(0, 16); packet.writeUInt16LE(equipmentSlot, 20);
  packet.writeUInt16LE(0, 22);
  return packet;
}

function createSelectHotbarPacket(sequence, slot) {
  const packet = Buffer.alloc(9);
  packet[0] = BINARY_MAGIC; packet[1] = PROTOCOL_VERSION; packet[2] = 29;
  packet.writeUInt32LE(sequence, 4); packet[8] = slot;
  return packet;
}

class SimulatedPlayer {
  constructor(index) {
    this.index = index;
    this.name = `${breakingMode ? "mining-bot" : "bot"}-${index + 1}`;
    this.socket = new WebSocket(serverUrl);
    this.sequence = 0;
    this.clientTick = 0;
    this.startedAt = Date.now() / 1000;
    this.timer = null;

    this.socket.on("open", () => {
      this.socket.send(JSON.stringify({
        v: PROTOCOL_VERSION,
        type: "join",
        requestId: ++this.sequence,
        payload: {
          guestId: this.name,
          capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "furnace-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1"],
        },
      }));
    });

    this.socket.on("message", (data, isBinary) => {
      if (isBinary) {
        if (data[0] === BINARY_MAGIC && data[2] === 32 && data[8] === 1)
          this.configureEquipmentFromSnapshot(data);
        return;
      }
      const message = JSON.parse(data.toString());
      if (message.type === "welcome") {
        console.log(`${this.name} joined as entity ${message.payload.entityId}`);
        this.startMovement();
      } else if (message.type === "error") {
        console.error(`${this.name}: ${message.payload?.message}`);
      }
    });

    this.socket.on("close", (code, reason) => {
      if (this.timer !== null) clearInterval(this.timer);
      console.log(`${this.name} disconnected: ${code} ${reason.toString()}`);
    });

    this.socket.on("error", (error) => {
      console.error(`${this.name} connection error: ${error.message}`);
    });
  }

  configureEquipmentFromSnapshot(packet) {
    const slotCount = packet.readUInt16LE(18);
    let offset = 20;
    const armorSlots = new Map([[605, 0], [606, 1], [607, 2], [608, 3]]);
    for (let inventorySlot = 0; inventorySlot < slotCount; inventorySlot++) {
      const itemId = packet.readUInt16LE(offset);
      const componentLength = packet.readUInt32LE(offset + 4);
      const equipmentSlot = armorSlots.get(itemId);
      if (equipTestArmor && equipmentSlot !== undefined)
        this.socket.send(createContainerMovePacket(++this.sequence, inventorySlot, equipmentSlot));
      if ((itemId === 504 || (itemId >= 1101 && itemId <= 1104)) && inventorySlot < 6)
        this.socket.send(createSelectHotbarPacket(++this.sequence, inventorySlot));
      offset += 8 + componentLength;
    }
  }

  startMovement() {
    if (this.timer !== null) return;

    const radius = 2.5 + this.index * 0.75;
    const angularSpeed = 0.45 + this.index * 0.03;
    const phase = (Math.PI * 2 * this.index) / botCount;

    this.timer = setInterval(() => {
      if (this.socket.readyState !== WebSocket.OPEN) return;

      const elapsed = Date.now() / 1000 - this.startedAt;
      const angle = phase + elapsed * angularSpeed;
      const x = breakingMode ? spawnX : spawnX + Math.cos(angle) * radius;
      const z = breakingMode ? spawnZ : spawnZ + Math.sin(angle) * radius;
      const velocityX = breakingMode ? 0 : -Math.sin(angle) * radius * angularSpeed;
      const velocityZ = breakingMode ? 0 : Math.cos(angle) * radius * angularSpeed;
      const yaw = breakingMode ? 0 : Math.atan2(velocityX, velocityZ) * 180 / Math.PI;

      this.clientTick++;
      this.sequence++;
      this.socket.send(createTransformPacket(this.sequence, this.clientTick, {
        x,
        y: spawnY,
        z,
        velocityX,
        velocityY: 0,
        velocityZ,
        yaw,
        pitch: breakingMode ? 20 : Math.sin(elapsed * 0.7 + phase) * 20,
        flags: breakingMode ? 4 : this.index % 2 === 0 ? 2 : 0,
      }));
    }, 1000 / sendRate);
  }

  close() {
    if (this.timer !== null) clearInterval(this.timer);
    this.socket.close(1000, "Bot runner stopped");
  }
}

console.log(`Connecting ${botCount} ${breakingMode ? "mining" : "movement"} bots to ${serverUrl} at ${sendRate} packets/sec`);
const bots = Array.from({ length: botCount }, (_, index) => new SimulatedPlayer(index));

function shutdown() {
  for (const bot of bots) bot.close();
  setTimeout(() => process.exit(0), 250).unref();
}

process.once("SIGINT", shutdown);
process.once("SIGTERM", shutdown);
