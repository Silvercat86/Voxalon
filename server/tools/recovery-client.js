const WebSocket = require("ws");
const { readFile, writeFile } = require("node:fs/promises");

function option(name) {
  const prefix = `--${name}=`;
  return process.argv.slice(2).find(value => value.startsWith(prefix))?.slice(prefix.length);
}

const serverUrl = option("url") ?? "ws://127.0.0.1:3000";
const statePath = option("state");
const verify = process.argv.includes("--verify");
if (!statePath) throw new Error("--state=<path> is required");

function createTransform(sequence, x, y, z) {
  const packet = Buffer.alloc(45);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = 10;
  packet.writeUInt32LE(sequence, 4); packet.writeUInt32LE(1, 8);
  packet.writeFloatLE(x, 12); packet.writeFloatLE(y, 16); packet.writeFloatLE(z, 20);
  packet.writeFloatLE(0, 24); packet.writeFloatLE(0, 28); packet.writeFloatLE(0, 32);
  packet.writeFloatLE(0, 36); packet.writeFloatLE(0, 40);
  return packet;
}

async function run() {
  const prior = verify ? JSON.parse(await readFile(statePath, "utf8")) : undefined;
  const result = await new Promise((resolve, reject) => {
    const socket = new WebSocket(serverUrl);
    const timeout = setTimeout(() => {
      socket.close();
      reject(new Error("Recovery client welcome timeout"));
    }, 5000);
    let credentials;
    let restoredTransform;

    socket.on("error", reject);
    socket.on("open", () => socket.send(JSON.stringify({
      v: 1,
      type: "join",
      payload: {
        ...(prior === undefined ? {} : { guestPlayerId: prior.credentials.playerId, guestToken: prior.credentials.guestToken }),
        capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "container-sessions-v1", "furnace-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1"],
      },
    })));
    socket.on("message", (data, binary) => {
      if (binary && data[0] === 0xb7 && data[2] === 35) {
        restoredTransform = { x: data.readFloatLE(12), y: data.readFloatLE(16), z: data.readFloatLE(20) };
        return;
      }
      if (binary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "error") reject(new Error(message.payload?.message ?? "Recovery join rejected"));
      if (message.type !== "welcome") return;
      credentials = { playerId: message.payload.playerId, guestToken: message.payload.guestToken };
      if (!verify) {
        // Move a short distance from the production spawn so the recovery check
        // exercises persistence without asking the anti-teleport guard to accept a teleport.
        setTimeout(() => socket.send(createTransform(1, 802, 100, 802)), 250);
        setTimeout(() => socket.close(1000, "Recovery state written"), 500);
      } else setTimeout(() => socket.close(1000, "Recovery state verified"), 150);
    });
    socket.on("close", () => {
      clearTimeout(timeout);
      resolve({ credentials, restoredTransform });
    });
  });

  if (prior === undefined) {
    if (!result.credentials?.playerId || !result.credentials?.guestToken)
      throw new Error("Recovery client did not receive guest credentials");
    await writeFile(statePath, JSON.stringify({ credentials: result.credentials }));
    return;
  }
  if (result.credentials?.playerId !== prior.credentials.playerId)
    throw new Error("Backup restore changed the authenticated player identity");
  const transform = result.restoredTransform;
  if (!transform || Math.abs(transform.x - 802) > 0.01 || Math.abs(transform.y - 100) > 0.01 || Math.abs(transform.z - 802) > 0.01)
    throw new Error(`Backup restore did not recover the authoritative position: ${JSON.stringify(transform)}`);
}

run().catch(error => { console.error(error); process.exitCode = 1; });
