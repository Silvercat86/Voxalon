/* eslint-disable no-console */
// Repeatable two-client model soak. The production WebSocket integration test
// covers wire behavior; this target stresses the same queue and furnace item
// rules for a long duration without making the normal suite take 30 minutes.
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { PlayerInventory } = require("../dist/player-inventory");
const { advanceFurnace } = require("../dist/furnace-service");
const { FurnaceOperationQueue } = require("../dist/furnace-operation-queue");

const option = process.argv.find(value => value.startsWith("--duration-ms="));
const durationMs = Number(option?.slice("--duration-ms=".length) ?? 1_800_000);
if (!Number.isInteger(durationMs) || durationMs < 1_000) throw new Error("duration must be an integer >= 1000ms");

(async () => {
  const furnace = new FurnaceBlockEntity({ x: 4, y: 64, z: 4 });
  const players = [new PlayerInventory({ slots: [{ itemId: 13, count: 64 }, { itemId: 1802, count: 64 }] }),
    new PlayerInventory({ slots: [{ itemId: 13, count: 64 }, { itemId: 1802, count: 64 }] })];
  const queue = new FurnaceOperationQueue();
  let now = 0, accepted = 0, rejected = 0;
  for (; now < durationMs; now += 250) {
    const player = players[(now / 250) & 1];
    await queue.run(furnace.position, async () => {
      // Insert input/fuel, retrieve output, close/reopen equivalent and an
      // occasional simultaneous extraction all share the same boundary.
      if (furnace.slots[0].itemId === 0) {
        if (furnace.moveWithPlayer(player, 0, 0, 1, false)) accepted++; else rejected++;
      }
      if (furnace.slots[1].itemId === 0) {
        if (furnace.moveWithPlayer(player, 1, 1, 1, false)) accepted++; else rejected++;
      }
      advanceFurnace(furnace, now);
      if (furnace.slots[2].itemId !== 0) {
        if (furnace.moveWithPlayer(player, 2, 2, 0, true)) accepted++; else rejected++;
      }
    });
  }
  await queue.drain();
  if (furnace.slots.some(slot => slot.count < 0) || players.some(player => player.snapshot().slots.some(slot => slot.count < 0)))
    throw new Error("Negative stack count during furnace soak");
  console.log(`Furnace soak: ${durationMs}ms, 2 clients, accepted=${accepted}, rejected=${rejected}, activeQueueDrained=true`);
})().catch(error => { console.error(error); process.exitCode = 1; });
