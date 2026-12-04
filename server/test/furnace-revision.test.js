const assert = require("node:assert/strict");
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { advanceFurnace } = require("../dist/furnace-service");

const furnace = new FurnaceBlockEntity({ x: 4, y: 64, z: 4 });
furnace.slots[0] = { itemId: 13, count: 2 };
furnace.slots[1] = { itemId: 1802, count: 1 };
furnace.state.lastUpdatedAtMs = 1000;
advanceFurnace(furnace, 1000); // consumes one fuel item
const afterFuel = furnace.revision;
assert.ok(afterFuel > 0, "Fuel stack mutation must increment the container revision");
advanceFurnace(furnace, 1250); // progress only
assert.equal(furnace.revision, afterFuel, "A progress-only tick must not invalidate a container move revision");
advanceFurnace(furnace, 11000); // completes a smelt
assert.ok(furnace.revision > afterFuel, "Smelt input/output mutation must increment the container revision");
console.log("Furnace revision semantics: OK");
