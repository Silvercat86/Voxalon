import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { appendFile, mkdir, rename, writeFile } from "node:fs/promises";
import { basename, dirname, extname, join } from "node:path";
import { BlockPositionData } from "./protocol";
import { RegionStore } from "./region-store";
import { decodeChunkRle, flatVoxelIndex, loadAndValidateWorldPackage } from "./world-package";
import { readWorldInstallManifest } from "./world-install";
import { BlockEntityStore } from "./block-entity-store";

const SIZE = 16 * 128 * 16;
const SUPPORTED_WORLD_GENERATOR_VERSIONS = new Set([1, 2, 3]);
const SUPPORTED_BLOCK_REGISTRY_VERSION = 1;
type FullChunk = { revision: number; voxels: Uint16Array };
type Manifest = { version: 3; revision: number; format: "mcr1-copy-on-write"; chunks: string[] };
type BaseRegionManifest = {
  version: 2;
  worldId: string;
  chunks: number;
  generatorVersion: number;
  blockRegistryVersion: number;
};

export interface WorldStateOptions {
  /** Empty worlds are only for explicit local development and test scenarios. */
  requireBaseWorld?: boolean;
}

export class WorldState {
  public readonly blockEntities: BlockEntityStore;
  /** Set instead of throwing so health endpoints can explain a blocked startup. */
  public readonly startupError?: Error;
  private revision = 0;
  private saveTimer?: NodeJS.Timeout;
  private readonly gameplayKeys = new Set<string>();
  private readonly base: RegionStore;
  private readonly admin: RegionStore;
  private readonly gameplay: RegionStore;
  private readonly walPath: string;
  private walPending: string[] = [];
  private walWriteChain: Promise<void> = Promise.resolve();
  private walTimer?: NodeJS.Timeout;
  private saveInProgress = false;
  private readonly saveIntervalMs = Math.max(100, Number.parseInt(process.env.WORLD_SAVE_INTERVAL_MS ?? "1000", 10));
  private readonly maximumChunksPerSave = Math.max(1, Number.parseInt(process.env.WORLD_SAVE_BATCH_CHUNKS ?? "64", 10));

  public constructor(
    private readonly filePath: string,
    private readonly basePath = process.env.WORLD_BASE_PATH ?? "data/base-world.json",
    private readonly adminPath = process.env.WORLD_ADMIN_PATH ?? "data/admin-world.json",
    options: WorldStateOptions = {},
  ) {
    this.base = new RegionStore(process.env.WORLD_BASE_REGION_PATH ?? join(dirname(basePath), "base-regions"));
    this.admin = new RegionStore(process.env.WORLD_ADMIN_REGION_PATH ?? join(dirname(adminPath), "admin-regions"));
    this.gameplay = new RegionStore(process.env.WORLD_GAMEPLAY_REGION_PATH ?? this.layerDirectory(filePath, "regions"));
    this.walPath = `${filePath}.wal`;
    this.blockEntities = new BlockEntityStore(process.env.WORLD_BLOCK_ENTITY_PATH ?? this.layerDirectory(filePath, "block-entities"));
    const requireBaseWorld = options.requireBaseWorld ?? process.env.SURVIVAL_WORLD_REQUIRED !== "0";
    try {
      this.importBaseIfNeeded(requireBaseWorld);
    } catch (error) {
      this.startupError = error instanceof Error ? error : new Error(String(error));
      console.error(`Base world is unavailable; startup is blocked: ${this.startupError.message}`);
    }
    this.importAdminIfNeeded();
    this.loadGameplay();
    this.replayWal();
  }

  public get(position: BlockPositionData): number | undefined {
    if (position.y < 0 || position.y >= 128) return undefined;
    const chunk = this.gameplay.get(Math.floor(position.x / 16), Math.floor(position.z / 16));
    return chunk?.voxels[this.index(position)];
  }

  public getResolvedVoxel(position: BlockPositionData): number | undefined {
    if (position.y < 0 || position.y >= 128) return undefined;
    const x = Math.floor(position.x / 16), z = Math.floor(position.z / 16);
    // A missing chunk is air. Avoid allocating a 32,768-voxel empty chunk for
    // every collision probe against unloaded or intentionally empty terrain.
    const chunk = this.gameplay.get(x, z) ?? this.admin.get(x, z) ?? this.base.get(x, z);
    return chunk === undefined ? 0 : chunk.voxels[this.index(position)];
  }

  public set(position: BlockPositionData, voxel: number): void {
    this.appendWal(position, voxel, this.revision + 1);
    this.applyChange(position, voxel, this.revision + 1);
    this.scheduleSave();
  }

  private applyChange(position: BlockPositionData, voxel: number, revision: number): void {
    const x = Math.floor(position.x / 16), z = Math.floor(position.z / 16);
    this.revision = Math.max(this.revision, revision);
    if (this.gameplay.get(x, z) === undefined) {
      const inherited = this.admin.get(x, z) ?? this.base.get(x, z);
      this.gameplay.put(x, z, inherited?.voxels ?? new Uint16Array(SIZE), inherited?.revision ?? 0);
    }
    this.gameplay.updateVoxel(x, z, this.index(position), voxel, this.revision);
    this.gameplayKeys.add(WorldState.key(x, z));
  }

  public getChunk(x: number, z: number): FullChunk {
    return this.resolve(x, z);
  }

  public getChunkAsync(x: number, z: number): Promise<FullChunk> {
    return this.resolveAsync(x, z);
  }

  public flush(): void {
    if (this.saveTimer !== undefined) clearTimeout(this.saveTimer);
    if (this.walTimer !== undefined) clearTimeout(this.walTimer);
    this.saveTimer = undefined;
    this.walTimer = undefined;
    while (this.gameplay.flush(this.maximumChunksPerSave)) { /* drain on shutdown */ }
    this.blockEntities.removeLoadedOrphans(position => (this.getResolvedVoxel(position) ?? 0) & 0xff);
    this.blockEntities.flush();
    this.writeManifest();
    this.clearWal();
  }

  public async close(): Promise<void> {
    if (this.saveTimer !== undefined) clearTimeout(this.saveTimer);
    if (this.walTimer !== undefined) clearTimeout(this.walTimer);
    this.saveTimer = undefined;
    this.walTimer = undefined;
    while (this.saveInProgress) await new Promise<void>(resolve => setImmediate(resolve));
    this.flushWalPending();
    await this.walWriteChain;
    while (await this.gameplay.flushAsync(this.maximumChunksPerSave)) { /* drain on shutdown */ }
    this.blockEntities.removeLoadedOrphans(position => (this.getResolvedVoxel(position) ?? 0) & 0xff);
    await this.blockEntities.close();
    await this.writeManifestAsync();
    this.walWriteChain = this.walWriteChain.then(() => writeFile(this.walPath, ""));
    await this.walWriteChain;
  }

  public async flushBlockEntities(): Promise<void> { await this.blockEntities.flushAsync(); }

  /** Waits until queued write-ahead records are durable without flushing world regions. */
  public async flushWriteAheadLog(): Promise<void> {
    if (this.walTimer !== undefined) clearTimeout(this.walTimer);
    this.walTimer = undefined;
    this.flushWalPending();
    await this.walWriteChain;
  }

  private async flushScheduled(): Promise<void> {
    if (this.saveInProgress) return;
    this.saveInProgress = true;
    this.saveTimer = undefined;
    try {
      this.flushWalPending();
      await this.walWriteChain;
      const savedRevision = this.revision;
      const hasMore = await this.gameplay.flushAsync(this.maximumChunksPerSave);
      await this.writeManifestAsync();
      if (!hasMore && this.revision === savedRevision && this.walPending.length === 0) {
        this.walWriteChain = this.walWriteChain.then(() => writeFile(this.walPath, ""));
        await this.walWriteChain;
      }
    } catch (error) {
      console.error("World save failed", error);
    } finally {
      this.saveInProgress = false;
      if (this.revision > 0 && (this.walPending.length > 0 || this.gameplay.hasDirtyChunks())) this.scheduleSave(0);
    }
  }

  private writeManifest(): void {
    this.atomic(this.filePath, { version: 3, revision: this.revision, format: "mcr1-copy-on-write", chunks: [...this.gameplayKeys] } satisfies Manifest);
  }

  private async writeManifestAsync(): Promise<void> {
    const value = { version: 3, revision: this.revision, format: "mcr1-copy-on-write", chunks: [...this.gameplayKeys] } satisfies Manifest;
    await mkdir(dirname(this.filePath), { recursive: true });
    const temp = `${this.filePath}.tmp`;
    await writeFile(temp, JSON.stringify(value));
    await rename(temp, this.filePath);
  }

  private resolve(x: number, z: number): FullChunk {
    return this.gameplay.get(x, z) ?? this.admin.get(x, z) ?? this.base.get(x, z) ?? { revision: 0, voxels: new Uint16Array(SIZE) };
  }

  private async resolveAsync(x: number, z: number): Promise<FullChunk> {
    return await this.gameplay.getAsync(x, z) ??
      await this.admin.getAsync(x, z) ??
      await this.base.getAsync(x, z) ??
      { revision: 0, voxels: new Uint16Array(SIZE) };
  }

  private importBaseIfNeeded(requireBaseWorld: boolean): void {
    const directory = process.env.WORLD_BASE_REGION_PATH ?? join(dirname(this.basePath), "base-regions");
    const marker = join(directory, "manifest.json");
    if (existsSync(marker)) {
      this.validateExistingBaseRegions(marker, directory, requireBaseWorld);
      console.log(`Using lazy base regions from ${directory}`);
      return;
    }
    if (!existsSync(this.basePath)) {
      if (requireBaseWorld) throw new Error(`Required base world is missing: ${this.basePath}`);
      console.warn("Starting with an explicitly allowed empty world (SURVIVAL_WORLD_REQUIRED=0)");
      return;
    }
    const world = loadAndValidateWorldPackage(this.basePath);
    this.validateWorldCompatibility(world.generatorVersion, world.blockRegistryVersion, this.basePath);
    if (world.chunks.length === 0) throw new Error(`Base world contains no chunks: ${this.basePath}`);
    let count = 0;
    let hasTerrain = false;
    for (const chunk of world.chunks) {
      const voxels = decodeChunkRle(Buffer.from(chunk.data, "base64"));
      if (!hasTerrain) hasTerrain = voxels.some(voxel => voxel !== 0);
      this.base.put(chunk.x, chunk.z, voxels, 0);
      if (++count % 64 === 0) this.base.flush();
    }
    if (!hasTerrain) throw new Error(`Base world contains no terrain: ${this.basePath}`);
    this.base.flush();
    this.atomic(marker, {
      version: 2,
      worldId: world.worldId,
      chunks: count,
      generatorVersion: world.generatorVersion,
      blockRegistryVersion: world.blockRegistryVersion,
    } satisfies BaseRegionManifest);
    console.log(`Imported ${count} base chunks into regions`);
  }

  private validateExistingBaseRegions(marker: string, directory: string, requireBaseWorld: boolean): void {
    if (!requireBaseWorld) return;
    let manifest: Partial<BaseRegionManifest>;
    try {
      manifest = JSON.parse(readFileSync(marker, "utf8")) as Partial<BaseRegionManifest>;
    } catch (error) {
      throw new Error(`Invalid base-region manifest ${marker}: ${error instanceof Error ? error.message : String(error)}`);
    }
    const chunkCount = manifest.chunks;
    if (!manifest.worldId || typeof chunkCount !== "number" || !Number.isInteger(chunkCount) || chunkCount <= 0)
      throw new Error(`Invalid base-region manifest ${marker}`);

    const installMarker = join(dirname(this.basePath), "world-install.json");
    if (existsSync(installMarker)) {
      if (!existsSync(this.basePath)) throw new Error(`Installed base package is missing: ${this.basePath}`);
      const installed = readWorldInstallManifest(installMarker);
      this.validateWorldCompatibility(installed.generatorVersion, installed.blockRegistryVersion, installMarker);
      if (manifest.version !== 2 || manifest.worldId !== installed.worldId ||
          chunkCount !== installed.chunkCount ||
          manifest.generatorVersion !== installed.generatorVersion ||
          manifest.blockRegistryVersion !== installed.blockRegistryVersion)
        throw new Error(`Base regions do not match world installation metadata: ${installMarker}`);
    } else if (existsSync(this.basePath)) {
      const world = loadAndValidateWorldPackage(this.basePath);
      this.validateWorldCompatibility(world.generatorVersion, world.blockRegistryVersion, this.basePath);
      if (world.worldId !== manifest.worldId || world.chunks.length !== chunkCount)
        throw new Error(`Base package does not match imported regions; re-import ${this.basePath} into ${directory}`);
      if (!world.chunks.some(chunk => decodeChunkRle(Buffer.from(chunk.data, "base64")).some(voxel => voxel !== 0)))
        throw new Error(`Base world contains no terrain: ${this.basePath}`);
      if (manifest.version !== 2 || manifest.generatorVersion !== world.generatorVersion ||
          manifest.blockRegistryVersion !== world.blockRegistryVersion) {
        this.atomic(marker, {
          version: 2,
          worldId: world.worldId,
          chunks: world.chunks.length,
          generatorVersion: world.generatorVersion,
          blockRegistryVersion: world.blockRegistryVersion,
        } satisfies BaseRegionManifest);
      }
    } else if (manifest.version !== 2) {
      throw new Error(`Base package is missing and region manifest cannot prove compatibility: ${this.basePath}`);
    } else {
      this.validateWorldCompatibility(manifest.generatorVersion, manifest.blockRegistryVersion, marker);
    }

    // A marker alone is not enough: force decoding the spawn-side region to
    // catch malformed headers or payloads before the server accepts a player.
    if (this.base.get(0, 0) === undefined)
      throw new Error(`Base regions do not contain required chunk 0,0: ${directory}`);
  }

  private validateWorldCompatibility(generatorVersion: unknown, blockRegistryVersion: unknown, source: string): void {
    if (typeof generatorVersion !== "number" || !SUPPORTED_WORLD_GENERATOR_VERSIONS.has(generatorVersion))
      throw new Error(`Unsupported world generator version in ${source}: ${String(generatorVersion)}`);
    if (blockRegistryVersion !== SUPPORTED_BLOCK_REGISTRY_VERSION)
      throw new Error(`Unsupported block registry version in ${source}: ${String(blockRegistryVersion)}`);
  }

  private importAdminIfNeeded(): void {
    const directory = process.env.WORLD_ADMIN_REGION_PATH ?? join(dirname(this.adminPath), "admin-regions");
    const marker = join(directory, "manifest.json");
    if (existsSync(marker) || !existsSync(this.adminPath)) return;
    const stored = JSON.parse(readFileSync(this.adminPath, "utf8")) as { version: number; revision?: number; blocks?: Record<string, number> };
    if (stored.version !== 1 || stored.blocks === undefined) throw new Error("Unsupported admin layer");
    const grouped = this.group(stored.blocks);
    for (const [key, changes] of grouped) {
      const [x, z] = key.split(",").map(Number);
      const voxels = (this.base.get(x, z)?.voxels ?? new Uint16Array(SIZE)).slice();
      for (const [index, voxel] of changes) voxels[index] = voxel;
      this.admin.put(x, z, voxels, stored.revision ?? 0);
    }
    this.admin.flush(); this.atomic(marker, { version: 1, chunks: grouped.size });
  }

  private loadGameplay(): void {
    if (!existsSync(this.filePath)) return;
    const stored = JSON.parse(readFileSync(this.filePath, "utf8")) as any;
    if (stored.version === 3) {
      this.revision = stored.revision ?? 0;
      for (const key of stored.chunks ?? []) this.gameplayKeys.add(key);
      console.log(`Using ${this.gameplayKeys.size} lazy gameplay chunks`); return;
    }
    let blocks: Record<string, number> | undefined = stored.version === 1 ? stored.blocks : undefined;
    if (stored.version === 2) blocks = this.readV2(stored.chunks);
    if (blocks === undefined) throw new Error("Unsupported gameplay layer");
    this.revision = stored.revision ?? 0;
    const grouped = this.group(blocks);
    for (const [key, changes] of grouped) {
      const [x, z] = key.split(",").map(Number);
      const voxels = (this.admin.get(x, z)?.voxels ?? this.base.get(x, z)?.voxels ?? new Uint16Array(SIZE)).slice();
      for (const [index, voxel] of changes) voxels[index] = voxel;
      this.gameplay.put(x, z, voxels, this.revision); this.gameplayKeys.add(key);
    }
    while (this.gameplay.flush(this.maximumChunksPerSave)) { /* finish migration */ }
    this.writeManifest();
    console.log(`Migrated ${grouped.size} gameplay chunks into regions`);
  }

  private readV2(chunks: Record<string, number>): Record<string, number> {
    const result: Record<string, number> = {}, directory = this.layerDirectory(this.filePath, "chunks");
    for (const key of Object.keys(chunks)) {
      const [x, z] = key.split(",").map(Number);
      const stored = JSON.parse(readFileSync(join(directory, `${x}_${z}.json`), "utf8")) as { blocks: Record<string, number> };
      for (const [flatKey, voxel] of Object.entries(stored.blocks)) {
        const flat = Number(flatKey), y = Math.floor(flat / 256), local = flat % 256;
        result[`${x * 16 + Math.floor(local / 16)},${y},${z * 16 + local % 16}`] = voxel;
      }
    } return result;
  }

  private group(blocks: Record<string, number>): Map<string, Map<number, number>> {
    const result = new Map<string, Map<number, number>>();
    for (const [blockKey, voxel] of Object.entries(blocks)) {
      const [x, y, z] = blockKey.split(",").map(Number);
      if (![x, y, z, voxel].every(Number.isInteger) || y < 0 || y >= 128 || voxel < 0 || voxel > 0xffff) continue;
      const key = WorldState.key(Math.floor(x / 16), Math.floor(z / 16));
      let chunk = result.get(key); if (chunk === undefined) result.set(key, chunk = new Map());
      chunk.set(flatVoxelIndex(((x % 16) + 16) % 16, y, ((z % 16) + 16) % 16), voxel);
    } return result;
  }

  private index(p: BlockPositionData): number { return flatVoxelIndex(((p.x % 16) + 16) % 16, p.y, ((p.z % 16) + 16) % 16); }
  private scheduleSave(delay = this.saveIntervalMs): void {
    if (this.saveTimer !== undefined) return;
    this.saveTimer = setTimeout(() => void this.flushScheduled(), delay);
    this.saveTimer.unref();
  }

  private appendWal(position: BlockPositionData, voxel: number, revision: number): void {
    this.walPending.push(`${JSON.stringify({ x: position.x, y: position.y, z: position.z, voxel, revision })}\n`);
    if (this.walTimer === undefined) {
      this.walTimer = setTimeout(() => {
        this.walTimer = undefined;
        this.flushWalPending();
      }, 25);
      this.walTimer.unref();
    }
  }

  private flushWalPending(): void {
    if (this.walPending.length === 0) return;
    const batch = this.walPending.join("");
    this.walPending = [];
    this.walWriteChain = this.walWriteChain.then(async () => {
      await mkdir(dirname(this.walPath), { recursive: true });
      await appendFile(this.walPath, batch);
    });
  }

  private replayWal(): void {
    if (!existsSync(this.walPath)) return;
    const lines = readFileSync(this.walPath, "utf8").split("\n").filter(Boolean);
    let replayed = 0;
    for (const line of lines) {
      try {
        const entry = JSON.parse(line) as { x: number; y: number; z: number; voxel: number; revision: number };
        if (![entry.x, entry.y, entry.z, entry.voxel, entry.revision].every(Number.isInteger)) continue;
        this.applyChange({ x: entry.x, y: entry.y, z: entry.z }, entry.voxel, entry.revision);
        replayed++;
      } catch { /* Ignore a partially written final WAL record. */ }
    }
    if (replayed > 0) {
      console.log(`Replayed ${replayed} world changes from WAL`);
      this.scheduleSave();
    }
  }

  private clearWal(): void { if (existsSync(this.walPath)) writeFileSync(this.walPath, ""); }
  private layerDirectory(path: string, suffix: string): string { return join(dirname(path), `${basename(path, extname(path))}-${suffix}`); }
  private atomic(path: string, value: unknown): void { mkdirSync(dirname(path), { recursive: true }); const temp = `${path}.tmp`; writeFileSync(temp, JSON.stringify(value)); renameSync(temp, path); }
  private static key(x: number, z: number): string { return `${x},${z}`; }
}
