import { createHash } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, renameSync, statSync, unlinkSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { decodeChunkRle, loadAndValidateWorldPackage, type WorldPackage } from "./world-package";

export type WorldInstallManifest = {
  version: 1;
  worldId: string;
  sha256: string;
  chunkCount: number;
  generatorVersion: number;
  blockRegistryVersion: number;
  installedAt: string;
};

function paths() {
  const basePath = resolve(process.env.WORLD_BASE_PATH ?? "data/base-world.json");
  const regionPath = resolve(process.env.WORLD_BASE_REGION_PATH ?? join(dirname(basePath), "base-regions"));
  return { basePath, regionPath, manifestPath: join(dirname(basePath), "world-install.json") };
}

function hashFile(path: string): string {
  return createHash("sha256").update(readFileSync(path)).digest("hex");
}

function validateWorld(path: string): WorldPackage {
  const world = loadAndValidateWorldPackage(path);
  if (![1, 2, 3].includes(world.generatorVersion) || world.blockRegistryVersion !== 1)
    throw new Error(`Unsupported world generator or block registry version: ${path}`);
  if (world.chunks.length === 0 ||
      !world.chunks.some(chunk => decodeChunkRle(Buffer.from(chunk.data, "base64")).some(voxel => voxel !== 0)))
    throw new Error(`Base world has no terrain: ${path}`);
  return world;
}

function manifestFor(path: string): WorldInstallManifest {
  const world = validateWorld(path);
  return { version: 1, worldId: world.worldId, sha256: hashFile(path),
    chunkCount: world.chunks.length, generatorVersion: world.generatorVersion,
    blockRegistryVersion: world.blockRegistryVersion, installedAt: new Date().toISOString() };
}

export function readWorldInstallManifest(path = paths().manifestPath): WorldInstallManifest {
  const value = JSON.parse(readFileSync(path, "utf8")) as Partial<WorldInstallManifest>;
  if (value.version !== 1 || typeof value.worldId !== "string" || !value.worldId ||
      typeof value.sha256 !== "string" || !/^[0-9a-f]{64}$/.test(value.sha256) ||
      !Number.isInteger(value.chunkCount) || (value.chunkCount ?? 0) <= 0 ||
      !Number.isInteger(value.generatorVersion) || !Number.isInteger(value.blockRegistryVersion) ||
      typeof value.installedAt !== "string")
    throw new Error(`Invalid world installation manifest: ${path}`);
  return value as WorldInstallManifest;
}

function writeManifest(path: string, value: WorldInstallManifest): void {
  const temporary = `${path}.tmp.${process.pid}`;
  writeFileSync(temporary, JSON.stringify(value, null, 2) + "\n", { flag: "wx" });
  renameSync(temporary, path);
}

function assertRegionMatch(regionPath: string, manifest: WorldInstallManifest): void {
  const marker = join(regionPath, "manifest.json");
  if (!existsSync(marker)) {
    if (existsSync(regionPath) && readdirSync(regionPath).length !== 0)
      throw new Error(`Base region import is incomplete: ${regionPath}`);
    return;
  }
  const region = JSON.parse(readFileSync(marker, "utf8")) as {
    worldId?: string; chunks?: number; generatorVersion?: number; blockRegistryVersion?: number;
  };
  if (region.worldId !== manifest.worldId || region.chunks !== manifest.chunkCount ||
      region.generatorVersion !== manifest.generatorVersion ||
      region.blockRegistryVersion !== manifest.blockRegistryVersion)
    throw new Error(`Base regions do not match the installed world: ${marker}`);
}

function status(): WorldInstallManifest {
  const { basePath, regionPath, manifestPath } = paths();
  if (!existsSync(basePath)) throw new Error(`Installed base world is missing: ${basePath}`);
  if (!existsSync(manifestPath))
    throw new Error(`World installation manifest is missing. Run 'bash deploy/world.sh adopt' for an existing world, or 'bash deploy/world.sh init <package>' for an empty volume.`);
  const manifest = readWorldInstallManifest(manifestPath);
  assertRegionMatch(regionPath, manifest);
  return manifest;
}

function adopt(): WorldInstallManifest {
  const { basePath, regionPath, manifestPath } = paths();
  if (!existsSync(basePath)) throw new Error(`No installed world to adopt: ${basePath}`);
  const actual = manifestFor(basePath);
  assertRegionMatch(regionPath, actual);
  if (existsSync(manifestPath)) {
    const installed = readWorldInstallManifest(manifestPath);
    if (installed.sha256 !== actual.sha256 || installed.worldId !== actual.worldId)
      throw new Error("Installed world differs from the saved manifest; no metadata was changed");
    return installed;
  }
  writeManifest(manifestPath, actual);
  return actual;
}

function init(source: string): WorldInstallManifest {
  const { basePath, regionPath, manifestPath } = paths();
  const directory = dirname(basePath);
  mkdirSync(directory, { recursive: true });
  if (readdirSync(directory).length !== 0 || existsSync(regionPath) || existsSync(manifestPath))
    throw new Error(`World volume is not empty: ${directory}. Use 'adopt' for an existing installation.`);
  if (!statSync(source).isFile()) throw new Error(`World source is not a regular file: ${source}`);
  const manifest = manifestFor(source);
  const temporary = `${basePath}.tmp.${process.pid}`;
  copyFileSync(source, temporary);
  try {
    if (hashFile(temporary) !== manifest.sha256)
      throw new Error("Source changed while copying; installation cancelled");
    renameSync(temporary, basePath);
    writeManifest(manifestPath, manifest);
  } finally {
    // A failed metadata write leaves the validated base copy available for 'adopt'.
    if (existsSync(temporary)) unlinkSync(temporary);
  }
  return manifest;
}

function verify(): WorldInstallManifest {
  const manifest = status();
  if (hashFile(paths().basePath) !== manifest.sha256)
    throw new Error("Installed base world hash differs from the saved manifest");
  validateWorld(paths().basePath);
  return manifest;
}

function main(): void {
  const command = process.argv[2];
  let manifest: WorldInstallManifest;
  switch (command) {
    case "status": manifest = status(); break;
    case "verify": manifest = verify(); break;
    case "adopt": manifest = adopt(); break;
    case "init":
      if (!process.argv[3]) throw new Error("Usage: world-install init <world-package.json>");
      manifest = init(resolve(process.argv[3]));
      break;
    default: throw new Error("Usage: world-install <init|adopt|status|verify> [world-package.json]");
  }
  console.log(JSON.stringify(manifest));
}

if (require.main === module) {
  try { main(); } catch (error) { console.error(error); process.exitCode = 1; }
}
