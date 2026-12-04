const { createHash } = require("node:crypto");
const { writeFileSync, mkdtempSync, rmSync } = require("node:fs");
const { join } = require("node:path");
const { tmpdir } = require("node:os");
const { decodeChunkRle, loadAndValidateWorldPackage } = require("../dist/world-package");

const directory = mkdtempSync(join(tmpdir(), "minecraft-world-package-"));
try {
  const encoded = Buffer.alloc(8);
  encoded.writeUInt16LE(16384, 0);
  encoded.writeUInt16LE(2, 2);
  encoded.writeUInt16LE(16384, 4);
  encoded.writeUInt16LE(0, 6);
  const data = encoded.toString("base64");
  const checksum = createHash("sha256").update(encoded).digest("hex");
  const path = join(directory, "world.json");
  writeFileSync(path, JSON.stringify({
    schemaVersion: 1,
    worldId: "fixture-world",
    worldName: "Fixture",
    seed: 42,
    generatorVersion: 1,
    blockRegistryVersion: 1,
    size: { chunksX: 1, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 },
    spawn: [0, 64, 0],
    chunks: [{ x: 0, z: 0, encoding: "ushort-rle-base64", checksum, data }],
  }));
  const world = loadAndValidateWorldPackage(path);
  const voxels = decodeChunkRle(Buffer.from(world.chunks[0].data, "base64"));
  if (voxels.length !== 32768 || voxels[0] !== 2 || voxels[32767] !== 0) {
    throw new Error("World package RLE order mismatch");
  }
  console.log("World package validation and RLE decoding: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
