const assert = require("node:assert/strict");
const { createHash } = require("node:crypto");
const { mkdtempSync, rmSync, writeFileSync } = require("node:fs");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { WorldState } = require("../dist/world-state.js");

function writePackage(path, { generatorVersion = 1, blockRegistryVersion = 1 } = {}) {
  const encoded = Buffer.alloc(8);
  encoded.writeUInt16LE(1, 0);
  encoded.writeUInt16LE(2, 2);
  encoded.writeUInt16LE(32_767, 4);
  encoded.writeUInt16LE(0, 6);
  writeFileSync(path, JSON.stringify({
    schemaVersion: 1,
    worldId: "readiness-fixture",
    worldName: "Readiness fixture",
    seed: 42,
    generatorVersion,
    blockRegistryVersion,
    size: { chunksX: 1, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 },
    spawn: [0, 64, 0],
    chunks: [{
      x: 0, z: 0, encoding: "ushort-rle-base64",
      checksum: createHash("sha256").update(encoded).digest("hex"),
      data: encoded.toString("base64"),
    }],
  }));
}

const directory = mkdtempSync(join(tmpdir(), "minecraft-world-readiness-"));
try {
  const missing = new WorldState(join(directory, "missing-world.json"), join(directory, "missing-base.json"), join(directory, "admin.json"), { requireBaseWorld: true });
  assert.match(missing.startupError?.message ?? "", /Required base world is missing/);

  const invalidBase = join(directory, "invalid-base.json");
  writeFileSync(invalidBase, "{not json");
  const invalid = new WorldState(join(directory, "invalid-world.json"), invalidBase, join(directory, "invalid-admin.json"), { requireBaseWorld: true });
  assert.ok(invalid.startupError, "invalid world package must block startup");

  const incompatibleBase = join(directory, "incompatible-base.json");
  writePackage(incompatibleBase, { blockRegistryVersion: 2 });
  const incompatible = new WorldState(join(directory, "incompatible-world.json"), incompatibleBase, join(directory, "incompatible-admin.json"), { requireBaseWorld: true });
  assert.match(incompatible.startupError?.message ?? "", /Unsupported block registry version/);

  const validBase = join(directory, "valid-base.json");
  writePackage(validBase);
  const valid = new WorldState(join(directory, "valid-world.json"), validBase, join(directory, "valid-admin.json"), { requireBaseWorld: true });
  assert.equal(valid.startupError, undefined, "valid base world must allow startup");
  assert.equal(valid.getResolvedVoxel({ x: 0, y: 0, z: 0 }), 2, "valid base terrain must resolve to a non-air chunk");
  valid.flush();

  const devBase = join(directory, "dev-base.json");
  writePackage(devBase, { generatorVersion: 3 });
  const dev = new WorldState(join(directory, "dev-world.json"), devBase, join(directory, "dev-admin.json"), { requireBaseWorld: true });
  assert.equal(dev.startupError, undefined, "development-generated world package must load");

  const futureBase = join(directory, "future-base.json");
  writePackage(futureBase, { generatorVersion: 4 });
  const future = new WorldState(join(directory, "future-world.json"), futureBase, join(directory, "future-admin.json"), { requireBaseWorld: true });
  assert.match(future.startupError?.message ?? "", /Unsupported world generator version/);

  // A package may still be present and valid while its lazily-read region data
  // is damaged. Startup must detect that before clients can request chunks.
  writeFileSync(join(directory, "base-regions", "r.0.0.mcr"), "broken region");
  const corruptRegions = new WorldState(join(directory, "valid-world.json"), validBase, join(directory, "valid-admin.json"), { requireBaseWorld: true });
  assert.match(corruptRegions.startupError?.message ?? "", /Unsupported region file/);

  console.log("Required base-world readiness validation: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
