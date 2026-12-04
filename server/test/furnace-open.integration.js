const WebSocket = require("ws");
const url = process.env.SERVER_URL, x = Number(process.env.TEST_X);
if (!url || !Number.isInteger(x)) throw new Error("Missing SERVER_URL or TEST_X");

const socket = new WebSocket(url);
const fail = error => { console.error(error); process.exitCode = 1; socket.close(); };
const timeout = setTimeout(() => fail(new Error("furnace reopen timed out")), 4000);
socket.on("error", fail);
socket.on("message", (data, binary) => {
  if (binary) return;
  const message = JSON.parse(data);
  if (message.type === "welcome") {
    const transform = Buffer.alloc(45); transform[0] = 0xb7; transform[1] = 1; transform[2] = 10;
    transform.writeUInt32LE(1, 4); transform.writeUInt32LE(1, 8);
    transform.writeFloatLE(x, 12); transform.writeFloatLE(20, 16); transform.writeFloatLE(30, 20);
    socket.send(transform);
    setTimeout(() => socket.send(JSON.stringify({ v: 1, type: "open_container", payload: { x, y: 20, z: 27 } })), 40);
  } else if (message.type === "container_opened") {
    if (message.payload?.kind !== 4) return fail(new Error("restart did not reopen furnace"));
    clearTimeout(timeout); console.log("Furnace restart recovery reopen: OK"); socket.close();
  } else if (message.type === "error") fail(new Error(`reopen rejected: ${message.payload?.code}`));
});
socket.once("open", () => socket.send(JSON.stringify({ v: 1, type: "join", payload: { capabilities:
  ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1"] } })));
