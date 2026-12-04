import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";

export interface WorldPackageChunk {
  x: number;
  z: number;
  encoding: "ushort-rle-base64";
  checksum: string;
  data: string;
}

export interface WorldPackage {
  schemaVersion: 1;
  worldId: string;
  worldName: string;
  seed: number;
  generatorVersion: number;
  blockRegistryVersion: number;
  size: { chunksX: number; chunksZ: number; chunkWidth: 16; chunkHeight: 128 };
  spawn: [number, number, number];
  chunks: WorldPackageChunk[];
}

export function decodeChunkRle(encoded: Buffer): Uint16Array {
  if (encoded.length === 0 || encoded.length % 4 !== 0) throw new Error("Invalid chunk RLE size");
  const result = new Uint16Array(16 * 128 * 16);
  let output = 0;
  for (let offset = 0; offset < encoded.length; offset += 4) {
    const count = encoded.readUInt16LE(offset);
    const voxel = encoded.readUInt16LE(offset + 2);
    if (count === 0 || output + count > result.length) throw new Error("Invalid chunk RLE run");
    result.fill(voxel, output, output + count);
    output += count;
  }
  if (output !== result.length) throw new Error("Incomplete chunk RLE payload");
  return result;
}

export function loadAndValidateWorldPackage(path: string): WorldPackage {
  const value = JSON.parse(readFileSync(path, "utf8")) as Partial<WorldPackage>;
  if (value.schemaVersion !== 1 || value.size === undefined || !Array.isArray(value.chunks)) {
    throw new Error("Unsupported world package schema");
  }
  if (value.size.chunkWidth !== 16 || value.size.chunkHeight !== 128) {
    throw new Error("Unsupported chunk dimensions");
  }
  if (!value.worldId || !value.worldName || !Number.isInteger(value.seed)) {
    throw new Error("Invalid world metadata");
  }
  const seen = new Set<string>();
  for (const chunk of value.chunks) {
    if (!Number.isInteger(chunk.x) || !Number.isInteger(chunk.z) ||
        chunk.x < 0 || chunk.z < 0 || chunk.x >= value.size.chunksX || chunk.z >= value.size.chunksZ) {
      throw new Error(`Invalid chunk coordinate ${chunk.x},${chunk.z}`);
    }
    const key = `${chunk.x},${chunk.z}`;
    if (seen.has(key)) throw new Error(`Duplicate chunk ${key}`);
    seen.add(key);
    if (chunk.encoding !== "ushort-rle-base64") throw new Error(`Unsupported encoding in chunk ${key}`);
    const binary = Buffer.from(chunk.data, "base64");
    const checksum = createHash("sha256").update(binary).digest("hex");
    if (checksum !== chunk.checksum.toLowerCase()) throw new Error(`Checksum mismatch in chunk ${key}`);
    decodeChunkRle(binary);
  }
  return value as WorldPackage;
}

export function flatVoxelIndex(localX: number, y: number, localZ: number): number {
  return y * 16 * 16 + localX * 16 + localZ;
}
