/* eslint-disable no-console */
// Deliberately separate from npm test: this is a repeatable scheduler cost
// check, not a timing-sensitive CI assertion.
const { performance } = require("node:perf_hooks");
const { writeFileSync } = require("node:fs");
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { advanceFurnace } = require("../dist/furnace-service");

function makeFurnaces(count, active) {
  return Array.from({ length: count }, (_, index) => {
    const furnace = new FurnaceBlockEntity({ x: index, y: 64, z: 0 });
    furnace.state.lastUpdatedAtMs = 0;
    if (active) {
      furnace.slots[0] = { itemId: 13, count: 64 };
      furnace.slots[1] = { itemId: 1802, count: 64 };
    }
    return furnace;
  });
}

function measure(label, furnaces, ticks = 100) {
  const started = performance.now();
  for (let tick = 0; tick < ticks; tick++) for (const furnace of furnaces) advanceFurnace(furnace, tick * 250);
  const elapsedMs = performance.now() - started;
  console.log(`${label}: ${furnaces.length} furnaces, ${ticks} ticks, ${elapsedMs.toFixed(2)}ms (${(elapsedMs / ticks).toFixed(3)}ms/tick)`);
  return elapsedMs;
}

const players = [1, 20, 50, 100, 200];
const furnacesPerPlayer = Number(process.env.PERF_FURNACES_PER_PLAYER ?? 4);
const ticks = Number(process.env.PERF_FURNACE_TICKS ?? 1000);
if (!Number.isInteger(furnacesPerPlayer) || furnacesPerPlayer < 1 || furnacesPerPlayer > 20 ||
    !Number.isInteger(ticks) || ticks < 1 || ticks > 10000)
  throw new Error("Invalid furnace benchmark size");
measure("warmup", makeFurnaces(200, true), 100);
const results = players.map(count => {
  const samples = Array.from({ length: 5 }, () =>
    measure("active", makeFurnaces(count * furnacesPerPlayer, true), ticks) / ticks).sort((a, b) => a - b);
  return { players: count, activeFurnaces: count * furnacesPerPlayer, ticks,
    repetitions: samples.length, msPerTickMedian: samples[2], msPerTickMax: samples[4] };
});
// The real scheduler does not iterate inactive furnaces on each tick.
const report = { benchmark: "furnace-advance", recordedAt: new Date().toISOString(), furnacesPerPlayer,
  inactiveFurnacesExcluded: 200 * furnacesPerPlayer, results };
const json = JSON.stringify(report, null, 2) + "\n";
if (process.env.PERF_OUTPUT_PATH) writeFileSync(process.env.PERF_OUTPUT_PATH, json);
console.log(json);
