const assert = require("node:assert/strict");
const { createHash } = require("node:crypto");
const { copyFileSync, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } = require("node:fs");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { spawnSync } = require("node:child_process");
const { WorldState } = require("../dist/world-state");

const directory = mkdtempSync(join(tmpdir(), "voxalon-world-install-"));
const source = join(directory, "sources", "base.json");
const data = join(directory, "data");
const base = join(data, "base-world.json");
const encoded = Buffer.alloc(8);
encoded.writeUInt16LE(16384, 0);
encoded.writeUInt16LE(2, 2);
encoded.writeUInt16LE(16384, 4);
encoded.writeUInt16LE(0, 6);
mkdirSync(join(directory, "sources"));
writeFileSync(source, JSON.stringify({
  schemaVersion: 1, worldId: "fixture-world", worldName: "Fixture", seed: 42,
  generatorVersion: 1, blockRegistryVersion: 1,
  size: { chunksX: 1, chunksZ: 1, chunkWidth: 16, chunkHeight: 128 },
  spawn: [0, 64, 0],
  chunks: [{ x: 0, z: 0, encoding: "ushort-rle-base64",
    checksum: createHash("sha256").update(encoded).digest("hex"), data: encoded.toString("base64") }],
}));

function command(name, argument, basePath = base) {
  return spawnSync(process.execPath, [join(__dirname, "..", "dist", "world-install.js"), name, ...(argument ? [argument] : [])], {
    encoding: "utf8", env: { ...process.env, WORLD_BASE_PATH: basePath },
  });
}

try {
  const installed = command("init", source);
  assert.equal(installed.status, 0, installed.stderr);
  const manifest = JSON.parse(installed.stdout);
  assert.equal(manifest.worldId, "fixture-world");
  assert.equal(manifest.sha256, createHash("sha256").update(readFileSync(source)).digest("hex"));
  assert.equal(readFileSync(base, "utf8"), readFileSync(source, "utf8"));
  assert.equal(command("init", source).status, 1, "Repeated initialization must fail");
  const firstStart = new WorldState(join(data, "world.json"), base, join(data, "admin-world.json"),
    { requireBaseWorld: true });
  assert.equal(firstStart.startupError, undefined);
  firstStart.flush();
  const nextStart = new WorldState(join(data, "world.json"), base, join(data, "admin-world.json"),
    { requireBaseWorld: true });
  assert.equal(nextStart.startupError, undefined);
  nextStart.flush();

  writeFileSync(source, "changed source");
  assert.equal(command("status").status, 0, "Status must not read the source package");
  assert.equal(command("verify").status, 0);
  assert.equal(command("adopt").status, 0, "Adopting an installed world is idempotent");

  const legacyBase = join(directory, "legacy-data", "base-world.json");
  mkdirSync(join(directory, "legacy-data"));
  copyFileSync(base, legacyBase);
  assert.equal(command("status", undefined, legacyBase).status, 1);
  const adopted = command("adopt", undefined, legacyBase);
  assert.equal(adopted.status, 0, adopted.stderr);
  assert.equal(JSON.parse(adopted.stdout).sha256, manifest.sha256);
  assert.equal(command("verify", undefined, legacyBase).status, 0);

  writeFileSync(base, "damaged runtime copy");
  assert.equal(command("verify").status, 1, "Verification must detect runtime changes");
  assert.equal(command("adopt").status, 1, "Adoption must not rewrite metadata for damaged data");
  console.log("World installation, adoption and runtime verification: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
