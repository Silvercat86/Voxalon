const assert = require("node:assert/strict");
const { mkdtempSync, rmSync, readFileSync, writeFileSync } = require("node:fs");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { WorldState } = require("../dist/world-state.js");
const { ClaimStore } = require("../dist/claim-store.js");
const { MeteorEvent, sampleMeteorRing } = require("../dist/meteor-event.js");
const { isMeteorScrap, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap.js");

function makeFlatSite(world, x, z) {
  for (let dx = -4; dx <= 4; dx++) for (let dz = -4; dz <= 4; dz++)
    if (dx * dx + dz * dz <= 16) world.set({ x: x + dx, y: 9, z: z + dz }, 2);
}

async function main() {
  const ring = { minDistance: 200, maxDistance: 400 };
  for (const random of [() => 0, () => .25, () => .5, () => .75, () => .999]) {
    const point = sampleMeteorRing(800, 800, ring, random);
    const distance = Math.hypot(point.x - 800, point.z - 800);
    assert.ok(distance >= 199 && distance <= 401);
  }
  const root = mkdtempSync(join(tmpdir(), "meteor-event-"));
  const worldPath = join(root, "world.json");
  const manifestPath = join(root, "meteor.json");
  const originalRandom = Math.random;
  try {
    const world = new WorldState(worldPath, join(root, "missing-base.json"), join(root, "missing-admin.json"),
      { requireBaseWorld: false });
    const claims = new ClaimStore(join(root, "claims.json"));
    // Fixed random position, with flat terrain under the meteor pod.
    let randomCalls = 0, seed = 123456789;
    Math.random = () => randomCalls++ < 2 ? .115 : ((seed = (1664525 * seed + 1013904223) >>> 0) / 2 ** 32);
    const x = 20 + Math.floor(.115 * (1580 - 20));
    const z = x;
    makeFlatSite(world, x, z);
    const changes = [], messages = [];
    const event = new MeteorEvent(manifestPath, world, claims,
      (position, voxel) => changes.push({ position, voxel }),
      (type, payload) => messages.push({ type, payload }),
      { firstDelayMs: 0, durationMs: 1000, intervalMs: 1000 });
    const started = Date.now();
    await event.tick(started);
    const active = event.activePayload();
    assert.ok(active && active.eventId);
    assert.equal(active.chestCount, 4);
    assert.equal(messages[0].type, "meteor_state");
    const manifest = JSON.parse(readFileSync(manifestPath, "utf8"));
    assert.equal(manifest.structure.length > 50, true);
    assert.equal(manifest.chests.length, 4);
    assert.equal(manifest.structure.every(position => world.getResolvedVoxel(position) === 16), true);
    const chestPosition = manifest.chests[0];
    const chest = world.blockEntities.getChest(chestPosition);
    for (let index = 0; index < manifest.chests.length; index++) {
      const slots = world.blockEntities.getChest(manifest.chests[index]).slots;
      assert.equal(slots.length, 18);
      assert.deepEqual(slots, manifest.loot[index]);
      assert.equal(slots.filter(slot => slot.itemId === NETHERITE_SCRAP_ITEM_ID && slot.count === 1 &&
        isMeteorScrap(slot.itemId, slot.components)).length, 1,
      "Every Meteor chest carries one NBT-tagged scrap trophy");
    }
    // Simulate a player taking loot, then restart. An active event must not refill it.
    const takenSlot = chest.slots.findIndex(slot => slot.itemId !== 0);
    chest.slots[takenSlot] = { itemId: 0, count: 0 };
    chest.revision++;
    world.blockEntities.markChanged(chestPosition);
    await world.flushBlockEntities();
    await world.close();
    const reloaded = new WorldState(worldPath, join(root, "missing-base.json"), join(root, "missing-admin.json"),
      { requireBaseWorld: false });
    const resumed = new MeteorEvent(manifestPath, reloaded, claims, () => {}, () => {},
      { firstDelayMs: 0, durationMs: 1000, intervalMs: 1000 });
    await resumed.recover();
    assert.equal(resumed.activePayload().eventId, active.eventId);
    assert.equal(reloaded.blockEntities.getChest(chestPosition).slots[takenSlot].itemId, 0);
    await resumed.tick(started + 2000);
    assert.equal(resumed.activePayload(), undefined);
    assert.equal(reloaded.blockEntities.getChest(chestPosition), undefined);
    assert.equal(reloaded.getResolvedVoxel(chestPosition), 0);
    assert.equal(manifest.structure.every(position => reloaded.getResolvedVoxel(position) === 0), true);
    await reloaded.close();
    assert.equal(changes.filter(value => value.voxel === 17).length, 4);
    const schedulePath = join(root, "old-schedule.json");
    const farNextAt = Date.now() + 1_800_000;
    writeFileSync(schedulePath, JSON.stringify({ version: 1, phase: "idle", nextAt: farNextAt }));
    const testTiming = { firstDelayMs: 300_000, durationMs: 180_000, intervalMs: 120_000 };
    new MeteorEvent(schedulePath, reloaded, claims, () => {}, () => {}, testTiming);
    const rescheduled = JSON.parse(readFileSync(schedulePath, "utf8"));
    assert.ok(rescheduled.nextAt <= Date.now() + 300_000);
    assert.ok(rescheduled.nextAt > Date.now() + 299_000);
    assert.deepEqual(rescheduled.schedule, testTiming);
    new MeteorEvent(schedulePath, reloaded, claims, () => {}, () => {}, testTiming);
    assert.equal(JSON.parse(readFileSync(schedulePath, "utf8")).nextAt, rescheduled.nextAt);
    const fixedWorld = new WorldState(join(root, "fixed-world.json"), join(root, "missing-base.json"),
      join(root, "missing-admin.json"), { requireBaseWorld: false });
    makeFlatSite(fixedWorld, 900, 780);
    const fixedEvent = new MeteorEvent(join(root, "fixed-meteor.json"), fixedWorld, claims,
      () => {}, () => {}, { firstDelayMs: 0, durationMs: 1000, intervalMs: 1000,
        fixedSite: { x: 900, z: 780 } });
    await fixedEvent.tick(Date.now());
    assert.deepEqual({ x: fixedEvent.activePayload().x, z: fixedEvent.activePayload().z },
      { x: 900, z: 780 });
    await fixedEvent.tick(Date.now() + 2000);
    await fixedEvent.tick(Date.now() + 2000);
    assert.deepEqual({ x: fixedEvent.activePayload().x, z: fixedEvent.activePayload().z },
      { x: 900, z: 780 });
    const skipped = [];
    const invalidEvent = new MeteorEvent(join(root, "invalid-meteor.json"), fixedWorld, claims,
      () => {}, (type, payload) => skipped.push({ type, payload }),
      { firstDelayMs: 0, fixedSite: { x: 900, z: 900 } });
    await invalidEvent.tick(Date.now());
    assert.equal(skipped[0].type, "meteor_spawn_skipped");
    assert.equal(skipped[0].payload.reason, "no_valid_landing_site");
    await fixedWorld.close();
    console.log("Meteor shared chests, restart and expiry: OK");
  } finally {
    Math.random = originalRandom;
    rmSync(root, { recursive: true, force: true });
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
