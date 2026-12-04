const assert = require("node:assert/strict");
const { createHash } = require("node:crypto");
const { mkdtempSync, readFileSync, rmSync, writeFileSync } = require("node:fs");
const { dirname, join, resolve } = require("node:path");
const { tmpdir } = require("node:os");
const { WorldState } = require("../dist/world-state");
const { importAdminChunks, planAdminChunkImport, applyAdminChunkImport } = require("../dist/admin-chunk-import");
const { encodeChunkRle } = require("../dist/region-store");
const { flatVoxelIndex } = require("../dist/world-package");

async function main() {
  const directory = mkdtempSync(join(tmpdir(), "admin-import-"));
  const paths = {
    basePath: join(directory, "base-world.json"), baseRegionPath: join(directory, "base-regions"),
    adminPath: join(directory, "admin-world.json"), adminRegionPath: join(directory, "admin-regions"),
    worldPath: join(directory, "world.json"),
  };
  const baseVoxels = new Uint16Array(16 * 128 * 16);
  baseVoxels[flatVoxelIndex(2, 10, 3)] = 2;
  const baseEncoded = encodeChunkRle(baseVoxels);
  const chunk = (x, z, encoded) => ({ x, z, encoding: "ushort-rle-base64",
    checksum: createHash("sha256").update(encoded).digest("hex"), data: encoded.toString("base64") });
  writeFileSync(paths.basePath, JSON.stringify({ schemaVersion: 1, worldId: "test-world", worldName: "Test",
    seed: 17, generatorVersion: 1, blockRegistryVersion: 1,
    size: { chunksX: 2, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 }, spawn: [2, 11, 3],
    chunks: [chunk(0, 0, baseEncoded), chunk(1, 0, baseEncoded)] }));
  const initial = new WorldState(paths.worldPath, paths.basePath, paths.adminPath);
  await initial.close();

  const adminVoxels = baseVoxels.slice();
  adminVoxels[flatVoxelIndex(2, 11, 3)] = 17;
  const adminPackage = join(directory, "admin-chunks.json");
  writeFileSync(adminPackage, JSON.stringify({ schemaVersion: 1, baseWorldId: "test-world", seed: 17,
    generatorVersion: 1, blockRegistryVersion: 1,
    size: { chunksX: 2, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 },
    chunks: [chunk(0, 0, encodeChunkRle(adminVoxels))] }));
  assert.equal(importAdminChunks(adminPackage, paths), 1);
  assert.equal(importAdminChunks(adminPackage, paths), 0, "identical admin chunk is left alone");
  const imported = new WorldState(paths.worldPath, paths.basePath, paths.adminPath);
  assert.equal(imported.getResolvedVoxel({ x: 2, y: 11, z: 3 }), 17);
  imported.set({ x: 2, y: 12, z: 3 }, 4);
  imported.set({ x: 18, y: 12, z: 3 }, 5);
  imported.set({ x: 18, y: 10, z: 3 }, 17);
  imported.blockEntities.ensureChest({ x: 2, y: 11, z: 3 });
  imported.blockEntities.ensureChest({ x: 18, y: 10, z: 3 });
  await imported.close();
  assert.equal(importAdminChunks(adminPackage, paths), 0, "unchanged admin preserves gameplay changes");
  const nextAdmin = adminVoxels.slice();
  nextAdmin[flatVoxelIndex(2, 11, 3)] = 18;
  writeFileSync(adminPackage, JSON.stringify({ schemaVersion: 1, baseWorldId: "test-world", seed: 17,
    generatorVersion: 1, blockRegistryVersion: 1,
    size: { chunksX: 2, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 },
    chunks: [chunk(0, 0, encodeChunkRle(nextAdmin))] }));
  const plan = planAdminChunkImport(adminPackage, paths);
  assert.equal(plan.changed.length, 1);
  assert.equal(plan.gameplayChunks, 1);
  assert.equal(plan.blockEntities, 1);
  const approvedPackage = readFileSync(adminPackage, "utf8");
  writeFileSync(adminPackage, `${approvedPackage} `);
  assert.throws(() => applyAdminChunkImport(plan), /changed after the plan/);
  writeFileSync(adminPackage, approvedPackage);
  writeFileSync(`${paths.worldPath}.wal`, '{"x":2,"y":1,"z":3,"voxel":1,"revision":99}\n');
  assert.throws(() => planAdminChunkImport(adminPackage, paths), /WAL is not empty/);
  writeFileSync(`${paths.worldPath}.wal`, "");
  assert.equal(importAdminChunks(adminPackage, paths), 1);
  const replaced = new WorldState(paths.worldPath, paths.basePath, paths.adminPath);
  assert.equal(replaced.getResolvedVoxel({ x: 2, y: 11, z: 3 }), 18);
  assert.equal(replaced.getResolvedVoxel({ x: 2, y: 12, z: 3 }), 0, "overlapping gameplay chunk was reset");
  assert.equal(replaced.getResolvedVoxel({ x: 18, y: 12, z: 3 }), 5, "other gameplay chunk survived");
  assert.equal(replaced.blockEntities.getChest({ x: 2, y: 11, z: 3 }), undefined);
  assert.notEqual(replaced.blockEntities.getChest({ x: 18, y: 10, z: 3 }), undefined);
  await replaced.close();
  assert.deepEqual(JSON.parse(readFileSync(paths.worldPath, "utf8")).chunks, ["1,0"]);
  assert.equal(JSON.parse(readFileSync(join(paths.adminRegionPath, "manifest.json"), "utf8")).baseWorldId, "test-world");
  console.log("Admin chunk import, differential replacement and scoped gameplay reset: OK");
  assert.equal(resolve(dirname(directory)).toLowerCase(), resolve(tmpdir()).toLowerCase());
  rmSync(directory, { recursive: true, force: true });
}

main().catch(error => { console.error(error); process.exitCode = 1; });
