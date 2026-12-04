import { createHash, randomUUID } from "node:crypto";
import { closeSync, copyFileSync, existsSync, mkdirSync, openSync, readFileSync, readSync, renameSync,
  unlinkSync, writeFileSync } from "node:fs";
import { basename, dirname, extname, join, resolve } from "node:path";
import { createInterface } from "node:readline/promises";
import { BlockEntityStore } from "./block-entity-store";
import { RegionStore } from "./region-store";
import { decodeChunkRle, type WorldPackageChunk } from "./world-package";

type AdminChunkPackage = {
  schemaVersion: 1;
  baseWorldId: string;
  seed: number;
  generatorVersion: number;
  blockRegistryVersion: number;
  size: { chunksX: number; chunksZ: number; chunkWidth: 16; chunkHeight: 128 };
  chunks: WorldPackageChunk[];
};

type BaseMetadata = {
  schemaVersion: number;
  worldId: string;
  seed: number;
  generatorVersion: number;
  blockRegistryVersion: number;
  size: { chunksX: number; chunksZ: number; chunkWidth: number; chunkHeight: number };
};

function readBaseMetadata(path: string): BaseMetadata {
  const file = openSync(path, "r");
  try {
    const buffer = Buffer.alloc(65536);
    const length = readSync(file, buffer, 0, buffer.length, 0);
    const prefix = buffer.toString("utf8", 0, length);
    const chunksAt = prefix.indexOf('"chunks"');
    if (chunksAt < 0) throw new Error(`Cannot read base world metadata from ${path}`);
    return JSON.parse(`${prefix.slice(0, chunksAt)}"chunks":[]}`) as BaseMetadata;
  } finally {
    closeSync(file);
  }
}

function validatePackage(path: string, base: BaseMetadata): Array<{ x: number; z: number; voxels: Uint16Array }> {
  const value = JSON.parse(readFileSync(path, "utf8")) as Partial<AdminChunkPackage>;
  if (value.schemaVersion !== 1 || !value.size || !Array.isArray(value.chunks) || value.chunks.length === 0)
    throw new Error("Invalid or empty admin chunk package");
  if (value.baseWorldId !== base.worldId || value.seed !== base.seed ||
      value.generatorVersion !== base.generatorVersion || value.blockRegistryVersion !== base.blockRegistryVersion ||
      value.size.chunkWidth !== 16 || value.size.chunkHeight !== 128 ||
      value.size.chunksX !== base.size.chunksX || value.size.chunksZ !== base.size.chunksZ)
    throw new Error("Admin chunks do not match the installed base world ID, seed, registry or dimensions");
  const seen = new Set<string>();
  return value.chunks.map(chunk => {
    if (!Number.isInteger(chunk.x) || !Number.isInteger(chunk.z) || chunk.x < 0 || chunk.z < 0 ||
        chunk.x >= value.size!.chunksX || chunk.z >= value.size!.chunksZ)
      throw new Error(`Invalid admin chunk coordinates ${chunk.x},${chunk.z}`);
    const key = `${chunk.x},${chunk.z}`;
    if (seen.has(key)) throw new Error(`Duplicate admin chunk ${key}`);
    seen.add(key);
    if (chunk.encoding !== "ushort-rle-base64" || typeof chunk.data !== "string" ||
        typeof chunk.checksum !== "string") throw new Error(`Invalid encoding in admin chunk ${key}`);
    const encoded = Buffer.from(chunk.data, "base64");
    const checksum = createHash("sha256").update(encoded).digest("hex");
    if (checksum !== chunk.checksum.toLowerCase()) throw new Error(`Checksum mismatch in admin chunk ${key}`);
    return { x: chunk.x, z: chunk.z, voxels: decodeChunkRle(encoded) };
  });
}

type ImportPaths = {
  basePath: string; baseRegionPath: string; adminPath: string; adminRegionPath: string; worldPath: string;
};
type Chunk = { x: number; z: number; voxels: Uint16Array };
type GameplayManifest = { version: 3; revision: number; format: "mcr1-copy-on-write"; chunks: string[] };
export type AdminImportPlan = {
  source: string; sourceHash: string; paths: ImportPaths; baseWorldId: string;
  totalChunks: number; changed: Chunk[]; gameplayChunks: number; blockEntities: number;
  gameplayManifest: GameplayManifest | undefined; gameplayRegionPath: string; blockEntityPath: string;
  existingAdminChunks: string[];
};

function gameplayManifest(worldPath: string): GameplayManifest | undefined {
  if (!existsSync(worldPath)) return undefined;
  const manifest = JSON.parse(readFileSync(worldPath, "utf8")) as Partial<GameplayManifest>;
  if (manifest.version !== 3 || manifest.format !== "mcr1-copy-on-write" ||
      !Number.isInteger(manifest.revision) || !Array.isArray(manifest.chunks) ||
      manifest.chunks.some(key => typeof key !== "string" || !/^-?\d+,-?\d+$/.test(key)))
    throw new Error(`Unsupported gameplay manifest ${worldPath}; start the server once to migrate it`);
  return manifest as GameplayManifest;
}

function requireCleanGameplayWal(worldPath: string): void {
  const walPath = `${worldPath}.wal`;
  if (existsSync(walPath) && readFileSync(walPath, "utf8").trim())
    throw new Error(`Gameplay WAL is not empty: ${walPath}; start and gracefully stop the server to recover it`);
}

function equalVoxels(left: Uint16Array | undefined, right: Uint16Array): boolean {
  if (left === undefined || left.length !== right.length) return false;
  for (let index = 0; index < right.length; index++) if (left[index] !== right[index]) return false;
  return true;
}

export function planAdminChunkImport(source: string, options: ImportPaths): AdminImportPlan {
  const base = readBaseMetadata(options.basePath);
  if (base.schemaVersion !== 1 || !base.worldId || !Number.isInteger(base.seed) ||
      !Number.isInteger(base.size?.chunksX) || base.size.chunksX <= 0 ||
      !Number.isInteger(base.size?.chunksZ) || base.size.chunksZ <= 0)
    throw new Error(`Invalid base world metadata in ${options.basePath}`);
  const baseMarker = join(options.baseRegionPath, "manifest.json");
  if (!existsSync(baseMarker)) throw new Error(`Base regions are not initialized: ${baseMarker}`);
  const marker = JSON.parse(readFileSync(baseMarker, "utf8")) as { worldId?: string };
  if (marker.worldId !== base.worldId) throw new Error("Installed base regions do not match the base package");

  const chunks = validatePackage(source, base);
  const baseStore = new RegionStore(options.baseRegionPath);
  const manifest = gameplayManifest(options.worldPath);
  requireCleanGameplayWal(options.worldPath);
  const gameplayKeys = new Set(manifest?.chunks ?? []);
  const gameplayRegionPath = process.env.WORLD_GAMEPLAY_REGION_PATH ??
    join(dirname(options.worldPath), `${basename(options.worldPath, extname(options.worldPath))}-regions`);
  const blockEntityPath = process.env.WORLD_BLOCK_ENTITY_PATH ??
    join(dirname(options.worldPath), `${basename(options.worldPath, extname(options.worldPath))}-block-entities`);
  const gameplayStore = new RegionStore(gameplayRegionPath);
  const adminStore = new RegionStore(options.adminRegionPath);
  const entities = new BlockEntityStore(blockEntityPath);
  const changed: Chunk[] = [];
  let gameplayChunks = 0, blockEntities = 0;
  for (const chunk of chunks) {
    const key = `${chunk.x},${chunk.z}`;
    if (baseStore.get(chunk.x, chunk.z) === undefined)
      throw new Error(`Base world has no chunk ${key}`);
    if (equalVoxels(adminStore.get(chunk.x, chunk.z)?.voxels, chunk.voxels)) continue;
    changed.push(chunk);
    const storedGameplay = gameplayStore.get(chunk.x, chunk.z);
    if (storedGameplay !== undefined && manifest === undefined)
      throw new Error(`Gameplay region contains chunk ${key} without a manifest; start and stop the server first`);
    if (gameplayKeys.has(key) || storedGameplay !== undefined) gameplayChunks++;
    blockEntities += entities.countInChunk(chunk.x, chunk.z);
  }

  const adminMarker = join(options.adminRegionPath, "manifest.json");
  if (!existsSync(adminMarker) && existsSync(options.adminPath))
    throw new Error(`Legacy admin data exists at ${options.adminPath}; start the server once to migrate it`);
  let existingAdminChunks: string[] = [];
  if (existsSync(adminMarker)) {
    const current = JSON.parse(readFileSync(adminMarker, "utf8")) as { baseWorldId?: string; importedChunks?: unknown };
    if (current.baseWorldId && current.baseWorldId !== base.worldId)
      throw new Error(`Existing admin layer belongs to a different base world: ${current.baseWorldId}`);
    if (Array.isArray(current.importedChunks))
      existingAdminChunks = current.importedChunks.filter((value): value is string => typeof value === "string");
  }
  return { source, sourceHash: createHash("sha256").update(readFileSync(source)).digest("hex"),
    paths: options, baseWorldId: base.worldId, totalChunks: chunks.length, changed,
    gameplayChunks, blockEntities, gameplayManifest: manifest, gameplayRegionPath,
    blockEntityPath, existingAdminChunks };
}

function affectedFiles(plan: AdminImportPlan): string[] {
  const files = new Set<string>([plan.paths.worldPath, `${plan.paths.worldPath}.wal`,
    join(plan.paths.adminRegionPath, "manifest.json")]);
  for (const chunk of plan.changed) {
    const region = `r.${Math.floor(chunk.x / 32)}.${Math.floor(chunk.z / 32)}`;
    files.add(join(plan.paths.adminRegionPath, `${region}.mcr`));
    files.add(join(plan.gameplayRegionPath, `${region}.mcr`));
    files.add(join(plan.blockEntityPath, `${region}.json`));
  }
  return [...files];
}

function backupAffectedFiles(plan: AdminImportPlan): { directory: string; entries: Array<{ path: string; existed: boolean; copy: string }> } {
  const directory = join(dirname(plan.paths.worldPath), "admin-import-backups",
    `${new Date().toISOString().replace(/[:.]/g, "-")}-${plan.sourceHash.slice(0, 8)}-${randomUUID().slice(0, 8)}`);
  mkdirSync(dirname(directory), { recursive: true });
  mkdirSync(directory, { recursive: false });
  const entries = affectedFiles(plan).map((path, index) => {
    const existed = existsSync(path), copy = join(directory, String(index));
    if (existed) copyFileSync(path, copy);
    return { path, existed, copy };
  });
  writeFileSync(join(directory, "backup.json"), JSON.stringify({ source: plan.source,
    sourceHash: plan.sourceHash, entries }, null, 2));
  return { directory, entries };
}

function restoreAffectedFiles(entries: Array<{ path: string; existed: boolean; copy: string }>): void {
  for (const entry of entries) {
    if (entry.existed) copyFileSync(entry.copy, entry.path);
    else if (existsSync(entry.path)) unlinkSync(entry.path);
  }
}

function writeAtomic(path: string, value: unknown): void {
  mkdirSync(dirname(path), { recursive: true });
  const temporary = `${path}.tmp`;
  writeFileSync(temporary, JSON.stringify(value));
  renameSync(temporary, path);
}

export function applyAdminChunkImport(plan: AdminImportPlan): number {
  if (plan.changed.length === 0) return 0;
  // Recheck the package after an interactive confirmation; the user approved this exact hash.
  if (createHash("sha256").update(readFileSync(plan.source)).digest("hex") !== plan.sourceHash)
    throw new Error("Admin package changed after the plan was displayed; nothing was imported");
  requireCleanGameplayWal(plan.paths.worldPath);
  const backup = backupAffectedFiles(plan);
  try {
    const gameplayStore = new RegionStore(plan.gameplayRegionPath);
    const entities = new BlockEntityStore(plan.blockEntityPath);
    const keysToRemove = new Set(plan.changed.map(chunk => `${chunk.x},${chunk.z}`));
    for (const chunk of plan.changed) {
      gameplayStore.delete(chunk.x, chunk.z);
      entities.removeChunk(chunk.x, chunk.z);
    }
    entities.flush();
    if (plan.gameplayManifest !== undefined &&
        plan.gameplayManifest.chunks.some(key => keysToRemove.has(key)))
      writeAtomic(plan.paths.worldPath, { ...plan.gameplayManifest,
        chunks: plan.gameplayManifest.chunks.filter(key => !keysToRemove.has(key)) });

    const adminStore = new RegionStore(plan.paths.adminRegionPath);
    for (const chunk of plan.changed) adminStore.put(chunk.x, chunk.z, chunk.voxels, 0);
    while (adminStore.flush()) { /* finish all region batches */ }
    const markerPath = join(plan.paths.adminRegionPath, "manifest.json");
    writeAtomic(markerPath, { version: 2, baseWorldId: plan.baseWorldId,
      sourceHash: plan.sourceHash,
      importedAt: new Date().toISOString(), importedChunks:
        [...new Set([...plan.existingAdminChunks, ...plan.changed.map(chunk => `${chunk.x},${chunk.z}`)])] });
  } catch (error) {
    restoreAffectedFiles(backup.entries);
    throw error;
  }
  for (const chunk of plan.changed) console.log(`[admin-import] Replaced chunk ${chunk.x},${chunk.z}`);
  console.log(`[admin-import] Replaced ${plan.changed.length} chunks; reset ${plan.gameplayChunks} gameplay chunks and ${plan.blockEntities} block entities. Backup: ${backup.directory}`);
  return plan.changed.length;
}

export function importAdminChunks(source: string, options: ImportPaths): number {
  return applyAdminChunkImport(planAdminChunkImport(source, options));
}

async function runCli(): Promise<void> {
  const source = process.argv[2];
  if (!source) throw new Error("Usage: node dist/admin-chunk-import.js <admin-chunks.json> (stop the game server first)");
  const worldPath = resolve(process.env.WORLD_PATH ?? "data/world.json");
  const basePath = resolve(process.env.WORLD_BASE_PATH ?? "data/base-world.json");
  const adminPath = resolve(process.env.WORLD_ADMIN_PATH ?? "data/admin-world.json");
  const adminRegionPath = resolve(process.env.WORLD_ADMIN_REGION_PATH ?? join(dirname(adminPath), "admin-regions"));
  const baseRegionPath = resolve(process.env.WORLD_BASE_REGION_PATH ?? join(dirname(basePath), "base-regions"));
  const plan = planAdminChunkImport(resolve(source), { basePath, baseRegionPath, adminPath, adminRegionPath, worldPath });
  console.log(`Admin package: ${plan.totalChunks} chunks; changed: ${plan.changed.length}.`);
  if (plan.changed.length === 0) { console.log("No changes. Gameplay was preserved."); return; }
  const xs = plan.changed.map(chunk => chunk.x), zs = plan.changed.map(chunk => chunk.z);
  console.log(`Affected chunk bounds: X ${Math.min(...xs)}..${Math.max(...xs)}, Z ${Math.min(...zs)}..${Math.max(...zs)}.`);
  console.log(`Affected block bounds: X ${Math.min(...xs) * 16}..${Math.max(...xs) * 16 + 15}, Z ${Math.min(...zs) * 16}..${Math.max(...zs) * 16 + 15}; full height 0..127.`);
  console.log(`Gameplay chunks to reset: ${plan.gameplayChunks}; block entities to remove: ${plan.blockEntities}.`);
  const phrase = `REPLACE ${plan.sourceHash.slice(0, 8)}`;
  if (!process.stdin.isTTY || !process.stdout.isTTY)
    throw new Error(`Interactive terminal required. Re-run without -T and confirm with: ${phrase}`);
  const prompt = createInterface({ input: process.stdin, output: process.stdout });
  let answer: string;
  try { answer = await prompt.question(`Type '${phrase}' to continue: `); }
  finally { prompt.close(); }
  if (answer.trim() !== phrase) { console.log("Cancelled; no data was changed."); return; }
  applyAdminChunkImport(plan);
}

if (require.main === module) {
  void runCli().catch(error => { console.error(error); process.exitCode = 1; });
}
