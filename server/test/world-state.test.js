const { existsSync, mkdirSync, readFileSync, writeFileSync } = require("node:fs");
const { join } = require("node:path");
const { WorldState } = require("../dist/world-state.js");

async function main() {
const testRoot = join(__dirname, "..", "..", "Temp", `world-state-${process.pid}-${Date.now()}`);
mkdirSync(testRoot, { recursive: true });
const missingBase = join(testRoot, "missing-base.json");
const missingAdmin = join(testRoot, "missing-admin.json");

const worldPath = join(testRoot, "world.json");
const world = new WorldState(worldPath, missingBase, missingAdmin, { requireBaseWorld: false });
if (world.getResolvedVoxel({ x: 9999, y: 64, z: -9999 }) !== 0)
  throw new Error("An unloaded chunk must resolve to air without changing world state");
world.set({ x: 1, y: 10, z: 2 }, 7);
world.set({ x: 17, y: 20, z: 3 }, 9);
world.flush();

const manifest = JSON.parse(readFileSync(worldPath, "utf8"));
if (manifest.version !== 3 || manifest.chunks.length !== 2) {
  throw new Error("Gameplay manifest was not saved by chunk");
}
if (!existsSync(join(testRoot, "world-regions", "r.0.0.mcr"))) {
  throw new Error("Gameplay region file is missing");
}

const reloaded = new WorldState(worldPath, missingBase, missingAdmin, { requireBaseWorld: false });
if (reloaded.getResolvedVoxel({ x: 1, y: 10, z: 2 }) !== 7 ||
    reloaded.getResolvedVoxel({ x: 17, y: 20, z: 3 }) !== 9) {
  throw new Error("Saved gameplay chunks did not reload correctly");
}

const legacyPath = join(testRoot, "legacy.json");
writeFileSync(legacyPath, JSON.stringify({
  version: 1,
  revision: 4,
  blocks: { "4,12,5": 11 },
}));
const legacy = new WorldState(legacyPath, missingBase, missingAdmin, { requireBaseWorld: false });
legacy.flush();
const migrated = JSON.parse(readFileSync(legacyPath, "utf8"));
if (migrated.version !== 3 || !existsSync(join(testRoot, "legacy-regions", "r.0.0.mcr"))) {
  throw new Error("Legacy gameplay state was not migrated");
}

const crashPath = join(testRoot, "crash.json");
const beforeCrash = new WorldState(crashPath, missingBase, missingAdmin, { requireBaseWorld: false });
beforeCrash.set({ x: 8, y: 30, z: 9 }, 13);
await beforeCrash.flushWriteAheadLog();
const recovered = new WorldState(crashPath, missingBase, missingAdmin, { requireBaseWorld: false });
if (recovered.getResolvedVoxel({ x: 8, y: 30, z: 9 }) !== 13) {
  throw new Error("Unsaved WAL change was not recovered");
}
recovered.flush();

const asyncPath = join(testRoot, "async.json");
const asyncWorld = new WorldState(asyncPath, missingBase, missingAdmin, { requireBaseWorld: false });
for (let index = 0; index < 200; index++) {
  asyncWorld.set({ x: index % 32, y: 40, z: Math.floor(index / 32) }, index + 1);
}
await asyncWorld.close();
const asyncReloaded = new WorldState(asyncPath, missingBase, missingAdmin, { requireBaseWorld: false });
if (asyncReloaded.getResolvedVoxel({ x: 7, y: 40, z: 6 }) !== 200) {
  throw new Error("Asynchronously saved region lost its latest change");
}

console.log("Region batching, reload, legacy migration and WAL recovery: OK");
}

main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
