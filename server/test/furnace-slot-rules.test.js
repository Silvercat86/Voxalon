const assert = require("node:assert/strict");
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { INVENTORY_SLOT_COUNT, PlayerInventory } = require("../dist/player-inventory");

function inventory(slot) {
  return new PlayerInventory({ slots: Array.from({ length: INVENTORY_SLOT_COUNT }, (_, index) => index === 0 ? slot : { itemId: 0, count: 0 }) });
}

// Input accepts only a registered smelting input, fuel only a registered fuel,
// and output has no insertion route at all.
const furnace = new FurnaceBlockEntity({ x: 0, y: 64, z: 0 });
assert.notEqual(furnace.moveWithPlayer(inventory({ itemId: 13, count: 1 }), 0, 0, 0, false), null);
assert.equal(furnace.slots[0].itemId, 13);
assert.equal(furnace.moveWithPlayer(inventory({ itemId: 9, count: 1 }), 0, 1, 0, false), null, "sand is not valid fuel");
assert.equal(furnace.moveWithPlayer(inventory({ itemId: 5, count: 1 }), 0, 2, 0, false), null, "output never accepts manual insert");

// Extraction must never use generic swap semantics to put a player item back
// into an output/fuel/input slot.
const output = new FurnaceBlockEntity({ x: 1, y: 64, z: 0 });
output.slots[2] = { itemId: 1803, count: 1 };
const dirtPlayer = inventory({ itemId: 1, count: 1 });
assert.equal(output.moveWithPlayer(dirtPlayer, 0, 2, 0, true), null, "output extraction cannot swap with dirt");
assert.deepEqual(output.slots[2], { itemId: 1803, count: 1 });
assert.equal(dirtPlayer.slot(0).itemId, 1);

const fuel = new FurnaceBlockEntity({ x: 2, y: 64, z: 0 });
fuel.slots[1] = { itemId: 1802, count: 1 };
assert.equal(fuel.moveWithPlayer(dirtPlayer, 0, 1, 0, true), null, "fuel extraction cannot swap invalid item into fuel");
assert.deepEqual(fuel.slots[1], { itemId: 1802, count: 1 });

const mergeTarget = inventory({ itemId: 1803, count: 10 });
assert.notEqual(output.moveWithPlayer(mergeTarget, 0, 2, 0, true), null, "same output stack may merge");
assert.equal(mergeTarget.slot(0).count, 11);
assert.equal(output.slots[2].itemId, 0);

assert.equal(output.move(2, 0), false, "direct furnace-to-furnace moves are unsupported and cannot bypass rules");
console.log("Furnace slot restrictions and swap protection: OK");
