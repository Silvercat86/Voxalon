const assert = require("node:assert/strict");
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { advanceFurnace, advanceFurnaceDetailed, FurnaceTickService } = require("../dist/furnace-service");

const furnace = new FurnaceBlockEntity({ x: 1, y: 64, z: 1 });
furnace.slots[0] = { itemId: 13, count: 2 };
furnace.slots[1] = { itemId: 1802, count: 1 };
furnace.state.lastUpdatedAtMs = 1_000;
advanceFurnace(furnace, 1_000);
assert.equal(furnace.slots[1].count, 0, "Fuel must be consumed by the furnace service");
advanceFurnace(furnace, 6_000);
advanceFurnace(furnace, 11_000);
assert.deepEqual(furnace.slots[2], { itemId: 1803, count: 1 }, "Iron ore must smelt into an iron ingot");
assert.equal(furnace.slots[0].count, 1, "Exactly one input is consumed per completed smelt");
const metricFurnace = new FurnaceBlockEntity({ x: 99, y: 64, z: 1 });
metricFurnace.slots[0] = { itemId: 13, count: 1 }; metricFurnace.slots[1] = { itemId: 1802, count: 1 };
metricFurnace.state.lastUpdatedAtMs = 0;
assert.equal(advanceFurnaceDetailed(metricFurnace, 10_000).completedSmelts, 1, "Completed-smelt telemetry must report real recipe completions");

const blocked = new FurnaceBlockEntity({ x: 2, y: 64, z: 1 });
blocked.slots[0] = { itemId: 9, count: 1 };
blocked.slots[1] = { itemId: 1802, count: 1 };
blocked.slots[2] = { itemId: 1803, count: 64 };
blocked.state.lastUpdatedAtMs = 1_000;
advanceFurnace(blocked, 1_000);
assert.equal(blocked.slots[1].count, 1, "Fuel must not be consumed while output cannot accept the recipe");
assert.equal(blocked.state.cookProgressMs, 0, "Blocked output resets cook progress");

const largeDelta = new FurnaceBlockEntity({ x: 3, y: 64, z: 1 });
largeDelta.slots[0] = { itemId: 13, count: 4 };
largeDelta.slots[1] = { itemId: 1802, count: 1 };
largeDelta.state.lastUpdatedAtMs = 0;
advanceFurnace(largeDelta, 40_000);
assert.equal(largeDelta.slots[0].itemId, 0, "A large elapsed interval consumes only available input");
assert.deepEqual(largeDelta.slots[2], { itemId: 1803, count: 4 }, "A large elapsed interval completes every whole smelt atomically");
assert.equal(largeDelta.state.burnRemainingMs, 40_000, "Fuel time is accounted from elapsed time, not tick count");

const fullOutput = new FurnaceBlockEntity({ x: 4, y: 64, z: 1 });
fullOutput.slots[0] = { itemId: 13, count: 1 };
fullOutput.slots[1] = { itemId: 1802, count: 1 };
fullOutput.slots[2] = { itemId: 1803, count: 64 };
fullOutput.state.lastUpdatedAtMs = 0;
advanceFurnace(fullOutput, 60_000);
assert.equal(fullOutput.slots[0].count, 1, "A full output never consumes input");
assert.equal(fullOutput.slots[1].count, 1, "A full output never consumes new fuel");
;(async () => {
  const scheduler = new FurnaceTickService();
  const idle = new FurnaceBlockEntity({ x: 10, y: 64, z: 1 });
  let scheduled = 0;
  scheduler.activate(idle);
  await scheduler.tick(1_000, async (_furnace, operation) => { scheduled++; return operation(); }, () => {});
  assert.equal(scheduled, 0, "Idle furnaces must not enter the active scheduler");

  const active = new FurnaceBlockEntity({ x: 11, y: 64, z: 1 });
  active.slots[0] = { itemId: 13, count: 1 };
  active.slots[1] = { itemId: 1802, count: 1 };
  active.state.lastUpdatedAtMs = 1_000;
  scheduler.activate(active);
  assert.equal(scheduler.activeCount, 1, "Active scheduler gauge reflects a processing furnace");
  // Quarantine uses this same deactivation path. It must take effect before a
  // subsequent tick can consume fuel or produce an item.
  scheduler.deactivate(active);
  const beforeQuarantineTick = JSON.stringify(active.snapshot());
  await scheduler.tick(1_250, async (_furnace, operation) => { scheduled++; return operation(); }, () => {});
  assert.equal(JSON.stringify(active.snapshot()), beforeQuarantineTick, "Deactivated/quarantined furnace cannot process while unavailable");
  assert.equal(scheduler.activeCount, 0, "Deactivated furnace is removed from the active scheduler immediately");
  scheduler.activate(active);
  await scheduler.tick(1_000, async (_furnace, operation) => { scheduled++; return operation(); }, () => {});
  assert.equal(scheduled, 1, "A furnace with valid input and fuel must activate");
  // A missing/invalid entity is represented by an inactive furnace after its
  // final tick; cleanup prevents it becoming a permanent active-set entry.
  active.slots[0] = { itemId: 0, count: 0 };
  active.state.burnRemainingMs = 0;
  await scheduler.tick(2_000, async (_furnace, operation) => { scheduled++; return operation(); }, () => {});
  const afterCleanup = scheduled;
  await scheduler.tick(3_000, async (_furnace, operation) => { scheduled++; return operation(); }, () => {});
  assert.equal(scheduled, afterCleanup, "Inactive/removed furnaces must be cleaned from scheduler iteration");
  console.log("Furnace processing, output protection and scheduler lifecycle: OK");
})().catch(error => { console.error(error); process.exitCode = 1; });
