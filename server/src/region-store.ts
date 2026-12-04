import { closeSync, existsSync, fsyncSync, mkdirSync, openSync, readSync, statSync, writeSync } from "node:fs";
import { mkdir, open, stat } from "node:fs/promises";
import { join } from "node:path";
import { decodeChunkRle } from "./world-package";

const MAGIC = Buffer.from("MCR1");
const REGION_SIZE = 32;
const ENTRY_SIZE = 16;
const ENTRY_COUNT = REGION_SIZE * REGION_SIZE;
const HEADER_SIZE = 8 + ENTRY_COUNT * ENTRY_SIZE;
const CHUNK_VOXELS = 16 * 128 * 16;

export interface RegionChunk {
  revision: number;
  voxels: Uint16Array;
}

export class RegionStore {
  private readonly cache = new Map<string, RegionChunk>();
  private readonly dirty = new Set<string>();
  private readonly missing = new Set<string>();
  private readonly pendingLoads = new Map<string, Promise<RegionChunk | undefined>>();

  public constructor(private readonly directory: string, private readonly maximumCachedChunks = 256) {}

  public get(chunkX: number, chunkZ: number): RegionChunk | undefined {
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    const cached = this.getCached(key);
    if (cached !== undefined) return cached;
    if (this.missing.has(key)) return undefined;

    const regionX = Math.floor(chunkX / REGION_SIZE);
    const regionZ = Math.floor(chunkZ / REGION_SIZE);
    const path = this.regionPath(regionX, regionZ);
    if (!existsSync(path)) { this.missing.add(key); return undefined; }

    const file = openSync(path, "r");
    try {
      this.validateHeader(file, path);
      const entry = Buffer.alloc(ENTRY_SIZE);
      readSync(file, entry, 0, ENTRY_SIZE, this.entryOffset(chunkX, chunkZ));
      const offset = entry.readUInt32LE(0);
      const length = entry.readUInt32LE(4);
      const revision = entry.readUInt32LE(8);
      if (offset === 0 || length === 0) { this.missing.add(key); return undefined; }
      if (offset < HEADER_SIZE || offset + length > statSync(path).size) {
        throw new Error(`Invalid chunk index in ${path}`);
      }
      const encoded = Buffer.alloc(length);
      readSync(file, encoded, 0, length, offset);
      const chunk = { revision, voxels: decodeChunkRle(encoded) };
      this.cacheChunk(key, chunk);
      return chunk;
    } finally {
      closeSync(file);
    }
  }

  public getAsync(chunkX: number, chunkZ: number): Promise<RegionChunk | undefined> {
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    const cached = this.getCached(key);
    if (cached !== undefined) return Promise.resolve(cached);
    if (this.missing.has(key)) return Promise.resolve(undefined);
    const pending = this.pendingLoads.get(key);
    if (pending !== undefined) return pending;
    const load = this.loadAsync(chunkX, chunkZ, key).finally(() => this.pendingLoads.delete(key));
    this.pendingLoads.set(key, load);
    return load;
  }

  public put(chunkX: number, chunkZ: number, voxels: Uint16Array, revision: number): void {
    if (voxels.length !== CHUNK_VOXELS) throw new Error("Invalid full chunk size");
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    this.missing.delete(key);
    this.cacheChunk(key, { revision, voxels: voxels.slice() });
    this.dirty.add(key);
  }

  /** Remove one persisted chunk index without disturbing neighbouring chunks in its region. */
  public delete(chunkX: number, chunkZ: number): boolean {
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    if (this.dirty.has(key)) throw new Error(`Cannot delete dirty chunk ${key}`);
    const path = this.regionPath(Math.floor(chunkX / REGION_SIZE), Math.floor(chunkZ / REGION_SIZE));
    if (!existsSync(path)) {
      this.cache.delete(key);
      this.missing.add(key);
      return false;
    }
    const file = openSync(path, "r+");
    try {
      this.validateHeader(file, path);
      const position = this.entryOffset(chunkX, chunkZ);
      const entry = Buffer.alloc(ENTRY_SIZE);
      if (readSync(file, entry, 0, ENTRY_SIZE, position) !== ENTRY_SIZE)
        throw new Error(`Invalid chunk index in ${path}`);
      if (entry.readUInt32LE(0) === 0 || entry.readUInt32LE(4) === 0) {
        this.cache.delete(key);
        this.missing.add(key);
        return false;
      }
      writeSync(file, Buffer.alloc(ENTRY_SIZE), 0, ENTRY_SIZE, position);
      fsyncSync(file);
      this.cache.delete(key);
      this.missing.add(key);
      return true;
    } finally {
      closeSync(file);
    }
  }

  public updateVoxel(chunkX: number, chunkZ: number, index: number, voxel: number, revision: number): void {
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    const chunk = this.cache.get(key);
    if (chunk === undefined) throw new Error(`Cannot update unloaded gameplay chunk ${key}`);
    chunk.voxels[index] = voxel;
    chunk.revision = revision;
    this.cache.delete(key);
    this.cache.set(key, chunk);
    this.dirty.add(key);
  }

  public flush(maximumChunks = Number.POSITIVE_INFINITY): boolean {
    const selected = [...this.dirty].slice(0, maximumChunks);
    const regions = new Map<string, Array<{ x: number; z: number; chunk: RegionChunk }>>();
    for (const key of selected) {
      const [x, z] = key.split(",").map(Number);
      const chunk = this.cache.get(key);
      if (chunk === undefined) continue;
      const regionKey = `${Math.floor(x / REGION_SIZE)},${Math.floor(z / REGION_SIZE)}`;
      let entries = regions.get(regionKey);
      if (entries === undefined) regions.set(regionKey, entries = []);
      entries.push({ x, z, chunk });
    }
    for (const [regionKey, chunks] of regions) {
      const [regionX, regionZ] = regionKey.split(",").map(Number);
      this.writeRegionBatch(regionX, regionZ, chunks);
    }
    for (const key of selected) this.dirty.delete(key);
    return this.dirty.size > 0;
  }

  public async flushAsync(maximumChunks = Number.POSITIVE_INFINITY): Promise<boolean> {
    const selected = [...this.dirty].slice(0, maximumChunks);
    const regions = new Map<string, Array<{ x: number; z: number; chunk: RegionChunk }>>();
    for (const key of selected) {
      const [x, z] = key.split(",").map(Number);
      const chunk = this.cache.get(key);
      if (chunk === undefined) continue;
      const regionKey = `${Math.floor(x / REGION_SIZE)},${Math.floor(z / REGION_SIZE)}`;
      let entries = regions.get(regionKey);
      if (entries === undefined) regions.set(regionKey, entries = []);
      // The live gameplay chunk remains mutable while asynchronous I/O is in
      // progress. Persist an immutable point-in-time snapshot and only clear
      // dirty when the live revision still matches it after the write.
      entries.push({ x, z, chunk: { revision: chunk.revision, voxels: chunk.voxels.slice() } });
    }
    for (const [regionKey, chunks] of regions) {
      const [regionX, regionZ] = regionKey.split(",").map(Number);
      await this.writeRegionBatchAsync(regionX, regionZ, chunks);
    }
    for (const key of selected) {
      const saved = regions.get(this.regionKeyForChunk(key))?.find(item => RegionStore.chunkKey(item.x, item.z) === key)?.chunk;
      if (saved !== undefined && this.cache.get(key)?.revision === saved.revision) this.dirty.delete(key);
    }
    return this.dirty.size > 0;
  }

  public evict(chunkX: number, chunkZ: number): void {
    const key = RegionStore.chunkKey(chunkX, chunkZ);
    if (!this.dirty.has(key)) this.cache.delete(key);
  }

  public hasDirtyChunks(): boolean {
    return this.dirty.size > 0;
  }

  private writeRegionBatch(
    regionX: number,
    regionZ: number,
    chunks: Array<{ x: number; z: number; chunk: RegionChunk }>,
  ): void {
    mkdirSync(this.directory, { recursive: true });
    const path = this.regionPath(regionX, regionZ);
    this.ensureRegion(path, regionX, regionZ);
    const encoded = chunks.map(entry => ({ ...entry, data: encodeChunkRle(entry.chunk.voxels) }));
    const file = openSync(path, "r+");
    try {
      let offset = statSync(path).size;
      const indexUpdates: Array<{ position: number; entry: Buffer }> = [];
      for (const item of encoded) {
        writeSync(file, item.data, 0, item.data.length, offset);
        const entry = Buffer.alloc(ENTRY_SIZE);
        entry.writeUInt32LE(offset, 0);
        entry.writeUInt32LE(item.data.length, 4);
        entry.writeUInt32LE(item.chunk.revision >>> 0, 8);
        indexUpdates.push({ position: this.entryOffset(item.x, item.z), entry });
        offset += item.data.length;
      }
      fsyncSync(file);
      for (const update of indexUpdates)
        writeSync(file, update.entry, 0, ENTRY_SIZE, update.position);
      fsyncSync(file);
    } finally {
      closeSync(file);
    }
  }

  private async writeRegionBatchAsync(
    regionX: number,
    regionZ: number,
    chunks: Array<{ x: number; z: number; chunk: RegionChunk }>,
  ): Promise<void> {
    await mkdir(this.directory, { recursive: true });
    const path = this.regionPath(regionX, regionZ);
    await this.ensureRegionAsync(path);
    const encoded = chunks.map(entry => ({ ...entry, data: encodeChunkRle(entry.chunk.voxels) }));
    const file = await open(path, "r+");
    try {
      let offset = (await stat(path)).size;
      const indexUpdates: Array<{ position: number; entry: Buffer }> = [];
      for (const item of encoded) {
        await file.write(item.data, 0, item.data.length, offset);
        const entry = Buffer.alloc(ENTRY_SIZE);
        entry.writeUInt32LE(offset, 0);
        entry.writeUInt32LE(item.data.length, 4);
        entry.writeUInt32LE(item.chunk.revision >>> 0, 8);
        indexUpdates.push({ position: this.entryOffset(item.x, item.z), entry });
        offset += item.data.length;
      }
      await file.sync();
      for (const update of indexUpdates)
        await file.write(update.entry, 0, ENTRY_SIZE, update.position);
      await file.sync();
    } finally {
      await file.close();
    }
  }

  private async ensureRegionAsync(path: string): Promise<void> {
    const header = Buffer.alloc(HEADER_SIZE);
    MAGIC.copy(header, 0);
    header.writeUInt16LE(1, 4);
    header.writeUInt16LE(REGION_SIZE, 6);
    let file;
    try {
      file = await open(path, "wx");
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code === "EEXIST") return;
      throw error;
    }
    try {
      await file.write(header, 0, header.length, 0);
      await file.sync();
    } finally {
      await file.close();
    }
  }

  private ensureRegion(path: string, regionX: number, regionZ: number): void {
    if (existsSync(path)) return;
    const header = Buffer.alloc(HEADER_SIZE);
    MAGIC.copy(header, 0);
    header.writeUInt16LE(1, 4);
    header.writeUInt16LE(REGION_SIZE, 6);
    const file = openSync(path, "wx");
    try {
      writeSync(file, header);
      fsyncSync(file);
    } finally {
      closeSync(file);
    }
  }

  private validateHeader(file: number, path: string): void {
    const header = Buffer.alloc(8);
    if (readSync(file, header, 0, 8, 0) !== 8 || !header.subarray(0, 4).equals(MAGIC) ||
        header.readUInt16LE(4) !== 1 || header.readUInt16LE(6) !== REGION_SIZE) {
      throw new Error(`Unsupported region file ${path}`);
    }
  }

  private async loadAsync(chunkX: number, chunkZ: number, key: string): Promise<RegionChunk | undefined> {
    const path = this.regionPath(Math.floor(chunkX / REGION_SIZE), Math.floor(chunkZ / REGION_SIZE));
    let file;
    try {
      file = await open(path, "r");
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code === "ENOENT") {
        this.missing.add(key);
        return undefined;
      }
      throw error;
    }
    try {
      const header = Buffer.alloc(8);
      const headerRead = await file.read(header, 0, 8, 0);
      if (headerRead.bytesRead !== 8 || !header.subarray(0, 4).equals(MAGIC) ||
          header.readUInt16LE(4) !== 1 || header.readUInt16LE(6) !== REGION_SIZE) {
        throw new Error(`Unsupported region file ${path}`);
      }
      const entry = Buffer.alloc(ENTRY_SIZE);
      await file.read(entry, 0, ENTRY_SIZE, this.entryOffset(chunkX, chunkZ));
      const offset = entry.readUInt32LE(0);
      const length = entry.readUInt32LE(4);
      const revision = entry.readUInt32LE(8);
      if (offset === 0 || length === 0) {
        this.missing.add(key);
        return undefined;
      }
      if (offset < HEADER_SIZE || offset + length > (await file.stat()).size)
        throw new Error(`Invalid chunk index in ${path}`);
      const encoded = Buffer.alloc(length);
      await file.read(encoded, 0, length, offset);
      const chunk = { revision, voxels: decodeChunkRle(encoded) };
      // A block update may have populated a newer cache entry while I/O was pending.
      const current = this.cache.get(key);
      if (current !== undefined) return current;
      this.cacheChunk(key, chunk);
      return chunk;
    } finally {
      await file.close();
    }
  }

  private entryOffset(chunkX: number, chunkZ: number): number {
    const localX = ((chunkX % REGION_SIZE) + REGION_SIZE) % REGION_SIZE;
    const localZ = ((chunkZ % REGION_SIZE) + REGION_SIZE) % REGION_SIZE;
    return 8 + (localZ * REGION_SIZE + localX) * ENTRY_SIZE;
  }

  private regionPath(regionX: number, regionZ: number): string {
    return join(this.directory, `r.${regionX}.${regionZ}.mcr`);
  }

  private regionKeyForChunk(key: string): string {
    const [x, z] = key.split(",").map(Number);
    return `${Math.floor(x / REGION_SIZE)},${Math.floor(z / REGION_SIZE)}`;
  }

  private cacheChunk(key: string, chunk: RegionChunk): void {
    this.cache.delete(key);
    this.cache.set(key, chunk);
    while (this.cache.size > this.maximumCachedChunks) {
      let evicted = false;
      for (const candidate of this.cache.keys()) {
        if (this.dirty.has(candidate)) continue;
        this.cache.delete(candidate);
        evicted = true;
        break;
      }
      if (!evicted) break;
    }
  }

  private getCached(key: string): RegionChunk | undefined {
    const cached = this.cache.get(key);
    if (cached === undefined) return undefined;
    this.cache.delete(key);
    this.cache.set(key, cached);
    return cached;
  }

  private static chunkKey(x: number, z: number): string {
    return `${x},${z}`;
  }
}

export function encodeChunkRle(voxels: Uint16Array): Buffer {
  if (voxels.length !== CHUNK_VOXELS) throw new Error("Invalid full chunk size");
  const runs: Array<{ count: number; voxel: number }> = [];
  for (const voxel of voxels) {
    const last = runs[runs.length - 1];
    if (last !== undefined && last.voxel === voxel && last.count < 0xffff) last.count++;
    else runs.push({ count: 1, voxel });
  }
  const encoded = Buffer.allocUnsafe(runs.length * 4);
  for (let index = 0; index < runs.length; index++) {
    encoded.writeUInt16LE(runs[index].count, index * 4);
    encoded.writeUInt16LE(runs[index].voxel, index * 4 + 2);
  }
  return encoded;
}
