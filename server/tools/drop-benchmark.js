// In-process ceiling test for authoritative item motion, spawn merging and pickup lookup.
// No production world, client sockets or timing assertions.
const { mkdtempSync, rmSync, writeFileSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { performance } = require("node:perf_hooks");
const { DropEntityStore } = require("../dist/drop-entity-store");

const counts = [1, 20, 50, 100, 200];
const layouts = ["distributed", "dense"];
const dropsPerPlayer = Number(process.env.PERF_DROPS_PER_PLAYER ?? 16);
const ticks = Number(process.env.PERF_DROP_TICKS ?? 40);
if (!Number.isInteger(dropsPerPlayer) || dropsPerPlayer < 1 || dropsPerPlayer > 64 ||
    !Number.isInteger(ticks) || ticks < 1 || ticks > 200)
  throw new Error("PERF_DROPS_PER_PLAYER=1..64 and PERF_DROP_TICKS=1..200 are required");

function percentile(values, fraction) {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.ceil(sorted.length * fraction) - 1)] ?? 0;
}

function playerPosition(layout, index) {
  if (layout === "dense") return { x: 200 + index % 20 * 2, z: 200 + Math.floor(index / 20) * 2 };
  return { x: index % 20 * 64, z: Math.floor(index / 20) * 64 };
}

async function profile(layout, players) {
  const temporary = mkdtempSync(path.join(os.tmpdir(), "voxalon-drop-perf-"));
  const store = new DropEntityStore(path.join(temporary, "drops.json"));
  try {
    const spawnDurations = [], tickDurations = [], lookupDurations = [];
    const positions = Array.from({ length: players }, (_, index) => playerPosition(layout, index));
    const merging = new DropEntityStore(path.join(temporary, "merging.json"));
    const mergeDurations = [];
    for (let player = 0; player < players; player++) {
      const { x, z } = positions[player];
      for (let number = 0; number < dropsPerPlayer; number++) {
        const started = performance.now();
        merging.spawn(2, 1, x + number % 4 * .2, 100, z + Math.floor(number / 4) * .2,
          undefined, 500, player + 1);
        mergeDurations.push(performance.now() - started);
      }
    }
    const mergedActiveCount = merging.all().length;
    await merging.close();
    for (let player = 0; player < players; player++) {
      const { x, z } = positions[player];
      for (let number = 0; number < dropsPerPlayer; number++) {
        // Full stacks cannot merge. This is the sustained item-entity ceiling.
        const started = performance.now();
        store.spawn(2, 64, x + number % 4 * .2, 100, z + Math.floor(number / 4) * .2,
          undefined, 500, player + 1);
        spawnDurations.push(performance.now() - started);
      }
    }
    const activeAfterSpawn = store.all().length;
    for (let tick = 0; tick < ticks; tick++) {
      const started = performance.now();
      store.step(() => false); // Falling items remain active for the entire sample.
      tickDurations.push(performance.now() - started);
      const pickupStarted = performance.now();
      for (const { x, z } of positions) store.nearby(x, 100.9, z, 2.6);
      lookupDurations.push(performance.now() - pickupStarted);
    }
    const flushStarted = performance.now();
    await store.flush();
    const flushMs = performance.now() - flushStarted;
    const result = { layout, players, dropsPerPlayer, ticks, activeAfterSpawn,
      mergeBurstTotalMs: mergeDurations.reduce((a, b) => a + b, 0),
      mergeBurstP95Ms: percentile(mergeDurations, .95), mergedActiveCount,
      spawnTotalMs: spawnDurations.reduce((a, b) => a + b, 0),
      spawnP95Ms: percentile(spawnDurations, .95),
      motionAverageMs: tickDurations.reduce((a, b) => a + b, 0) / ticks,
      motionP95Ms: percentile(tickDurations, .95), motionMaxMs: Math.max(...tickDurations),
      motionMaxTick: tickDurations.indexOf(Math.max(...tickDurations)) + 1,
      pickupLookupAverageMs: lookupDurations.reduce((a, b) => a + b, 0) / ticks,
      pickupLookupP95Ms: percentile(lookupDurations, .95), flushMs,
      rssMb: process.memoryUsage().rss / 1048576 };
    return result;
  } finally { rmSync(temporary, { recursive: true, force: true }); }
}

(async () => {
  const report = { startedAt: new Date().toISOString(), node: process.version,
    method: "16 single-item spawn merges/player plus 16 full item stacks/player by default; 40 active 20 Hz ticks without solid voxels; isolated stores",
    profiles: [] };
  for (const layout of layouts) for (const players of counts) {
    const result = await profile(layout, players);
    report.profiles.push(result);
    process.stderr.write(`${layout}/${players}: drops=${result.activeAfterSpawn} ` +
      `motionP95=${result.motionP95Ms.toFixed(2)}ms lookupP95=${result.pickupLookupP95Ms.toFixed(2)}ms\n`);
  }
  report.finishedAt = new Date().toISOString();
  const json = JSON.stringify(report, null, 2) + "\n";
  if (process.env.PERF_OUTPUT_PATH) writeFileSync(process.env.PERF_OUTPUT_PATH, json);
  process.stdout.write(json);
})().catch(error => { console.error(error); process.exitCode = 1; });
