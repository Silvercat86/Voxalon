const WebSocket = require("ws");

function argument(name, fallback) {
  const prefix = `--${name}=`;
  const value = process.argv.slice(2).find(item => item.startsWith(prefix));
  return value === undefined ? fallback : value.slice(prefix.length);
}

const url = argument("url", process.env.SERVER_URL ?? "ws://127.0.0.1:3000");
const count = Math.max(1, Number.parseInt(argument("count", "200"), 10));
const centerX = Number.parseFloat(argument("x", "40"));
const centerY = Number.parseFloat(argument("y", "61"));
const centerZ = Number.parseFloat(argument("z", "40"));
const sendRate = 10;

function packet(opcode, sequence, payloadSize) {
  const data = Buffer.alloc(8 + payloadSize);
  data[0] = 0xb7; data[1] = 1; data[2] = opcode;
  data.writeUInt32LE(sequence >>> 0, 4);
  return data;
}

class AmbientBot {
  constructor(index) {
    this.index = index;
    this.sequence = 0;
    this.clientTick = 0;
    this.angle = Math.PI * 2 * index / count;
    this.radius = 7 + index % 8 * 2.6;
    this.direction = index % 2 === 0 ? 1 : -1;
    this.speed = 0.12 + index % 7 * 0.015;
    this.stoppedUntil = 0;
    this.nextDecision = Date.now() + 1500 + Math.random() * 3500;
    this.nextAction = Date.now() + 2500 + Math.random() * 5000;
    this.lastChunk = "";
    this.placedBlock = null;
    this.socket = new WebSocket(url);
    this.socket.on("open", () => this.socket.send(JSON.stringify({
      v: 1, type: "join", requestId: ++this.sequence, payload: { guestId: `ambient-${index + 1}` },
    })));
    this.socket.on("message", (data, binary) => {
      if (binary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "welcome") this.start();
    });
    this.socket.on("error", error => console.error(`ambient-${index + 1}: ${error.message}`));
    this.timer = null;
  }

  send(data) {
    if (this.socket.readyState === WebSocket.OPEN) this.socket.send(data);
  }

  sendChunk(opcode, chunkX, chunkZ) {
    const data = packet(opcode, ++this.sequence, 8);
    data.writeInt32LE(chunkX, 8); data.writeInt32LE(chunkZ, 12);
    this.send(data);
  }

  updateChunk(x, z) {
    const chunkX = Math.floor(x / 16), chunkZ = Math.floor(z / 16);
    const key = `${chunkX},${chunkZ}`;
    if (key === this.lastChunk) return;
    if (this.lastChunk) {
      const [oldX, oldZ] = this.lastChunk.split(",").map(Number);
      this.sendChunk(27, oldX, oldZ);
    }
    this.lastChunk = key;
    this.sendChunk(26, chunkX, chunkZ);
  }

  blockCommand(opcode, position, voxel) {
    const data = packet(opcode, ++this.sequence, voxel === undefined ? 12 : 14);
    data.writeInt32LE(position.x, 8); data.writeInt32LE(position.y, 12); data.writeInt32LE(position.z, 16);
    if (voxel !== undefined) data.writeUInt16LE(voxel, 20);
    this.send(data);
  }

  act(x, z) {
    if (this.placedBlock !== null) {
      const target = this.placedBlock;
      this.blockCommand(22, target);
      setTimeout(() => this.blockCommand(24, target), 140);
      this.placedBlock = null;
      return;
    }
    const tangentX = -Math.sin(this.angle) * this.direction;
    const tangentZ = Math.cos(this.angle) * this.direction;
    const target = {
      x: Math.floor(x + tangentX * 2),
      y: Math.floor(centerY + 1),
      z: Math.floor(z + tangentZ * 2),
    };
    this.blockCommand(25, target, 2 + this.index % 3);
    this.placedBlock = target;
  }

  decide(now) {
    if (now < this.nextDecision) return;
    const roll = Math.random();
    if (roll < 0.3) this.stoppedUntil = now + 800 + Math.random() * 2400;
    else if (roll < 0.65) this.direction *= -1;
    this.speed = 0.1 + Math.random() * 0.16;
    this.nextDecision = now + 1800 + Math.random() * 4500;
  }

  start() {
    if (this.timer !== null) return;
    let previous = Date.now();
    this.timer = setInterval(() => {
      const now = Date.now();
      const delta = Math.min((now - previous) / 1000, 0.25);
      previous = now;
      this.decide(now);
      const moving = now >= this.stoppedUntil;
      if (moving) this.angle += this.direction * this.speed * delta;
      const radiusWave = Math.sin(now / 7000 + this.index) * 0.8;
      const radius = this.radius + radiusWave;
      const x = centerX + Math.cos(this.angle) * radius;
      const z = centerZ + Math.sin(this.angle) * radius;
      const velocityX = moving ? -Math.sin(this.angle) * radius * this.direction * this.speed : 0;
      const velocityZ = moving ? Math.cos(this.angle) * radius * this.direction * this.speed : 0;
      const transform = packet(10, ++this.sequence, 37);
      transform.writeUInt32LE(++this.clientTick, 8);
      transform.writeFloatLE(x, 12); transform.writeFloatLE(centerY, 16); transform.writeFloatLE(z, 20);
      transform.writeFloatLE(velocityX, 24); transform.writeFloatLE(0, 28); transform.writeFloatLE(velocityZ, 32);
      transform.writeFloatLE(Math.atan2(velocityX, velocityZ) * 180 / Math.PI, 36);
      transform.writeFloatLE(Math.sin(now / 900 + this.index) * 18, 40);
      transform[44] = moving && Math.abs(this.speed) > 0.2 ? 2 : 0;
      this.send(transform);
      this.updateChunk(x, z);
      if (now >= this.nextAction) {
        this.act(x, z);
        this.nextAction = now + 3500 + Math.random() * 5500;
      }
    }, 1000 / sendRate);
  }

  close() {
    if (this.timer !== null) clearInterval(this.timer);
    this.socket.close(1000, "Ambient test stopped");
  }
}

console.log(`Starting ${count} ambient bots around (${centerX}, ${centerY}, ${centerZ}) on ${url}`);
const bots = Array.from({ length: count }, (_, index) => new AmbientBot(index));
const shutdown = () => {
  for (const bot of bots) bot.close();
  setTimeout(() => process.exit(0), 300).unref();
};
process.once("SIGINT", shutdown);
process.once("SIGTERM", shutdown);
