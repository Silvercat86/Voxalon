const assert = require("node:assert/strict");
const { mkdtempSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { dropThrowFromPose } = require("../dist/drop-throw");
const { DropEntityStore } = require("../dist/drop-entity-store");

const fixedRandom = () => 0;
const forward = dropThrowFromPose({ x: 10, y: 20, z: 30, yaw: 0, pitch: 0 }, fixedRandom);
assert.equal(forward.x, 10);
assert.equal(forward.y, 21.5);
assert.equal(forward.z, 30);
assert.equal(forward.vz, .3);
assert.equal(forward.vy, .1);
const right = dropThrowFromPose({ x: 10, y: 20, z: 30, yaw: 90, pitch: 0 }, fixedRandom);
assert.equal(right.x, 10);
assert(right.vx > 0 && Math.abs(right.vz) < 1e-10);
const up = dropThrowFromPose({ x: 10, y: 20, z: 30, yaw: 0, pitch: 300 }, fixedRandom);
const down = dropThrowFromPose({ x: 10, y: 20, z: 30, yaw: 0, pitch: 60 }, fixedRandom);
assert(up.vy > forward.vy && down.vy < forward.vy, "pitch must aim the thrown item");

const directory = mkdtempSync(path.join(os.tmpdir(), "drop-throw-"));
try {
  const store = new DropEntityStore(path.join(directory, "drops.json"));
  const first = store.spawn(5, 1, forward.x, forward.y, forward.z, undefined, 2000, 7,
    { vx: forward.vx, vy: forward.vy, vz: forward.vz }).drop;
  const second = store.spawn(5, 1, forward.x, forward.y, forward.z, undefined, 2000, 7,
    { vx: forward.vx, vy: forward.vy, vz: forward.vz }).drop;
  assert.notEqual(first.id, second.id, "the newer thrown entity must retain its own ID");
  assert.equal(second.count, 2, "the newer thrown entity must absorb the older stack");
  assert.equal(store.get(first.id), undefined);
  assert.equal(first.vz, forward.vz);
  assert.equal(first.vy, forward.vy);
  assert(!store.canPickup(first, 7, first.createdAt + 1999));
  void store.close().finally(() => rmSync(directory, { recursive: true, force: true }));
} catch (error) {
  rmSync(directory, { recursive: true, force: true });
  throw error;
}
console.log("Look-directed item throw and launch state: OK");
