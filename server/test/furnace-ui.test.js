const assert = require("node:assert/strict");
const { FurnaceBlockEntity } = require("../dist/block-entity-store");
const { furnaceUiPack, furnaceWindowId } = require("../dist/application/furnace-ui");
const { validatePrimitiveUiPack, compatiblePrimitiveUiPack } = require("../dist/application/primitive-ui-pack");

const containerId = 0xfedcba98;
const furnace = new FurnaceBlockEntity({ x: 12, y: 64, z: -9 }, 1, [], {
  burnRemainingMs: 3_000, burnTotalMs: 10_000, cookProgressMs: 2_000, cookTotalMs: 10_000,
});
const pack = furnaceUiPack({ windows: [], entryPoints: [] }, containerId, furnace, true);
assert.equal(pack.windows.length, 1);
assert.equal(pack.windows[0].id, furnaceWindowId);
assert.equal(pack.windows[0].width, 1100);
assert.equal(pack.windows[0].height, 550);
const slots = pack.windows[0].primitives.filter(value => value.kind === "item_slot");
assert.equal(slots.length, 27);
assert.deepEqual(slots.filter(value => value.containerKind === "player_inventory")
  .map(value => value.slot).sort((a, b) => a - b), Array.from({ length: 24 }, (_, index) => index));
assert.deepEqual(slots.filter(value => value.containerKind === "furnace")
  .map(value => value.slot), [0, 1, 2]);
assert(slots.filter(value => value.containerKind === "furnace")
  .every(value => value.containerId === containerId));
const primitives = pack.windows[0].primitives;
assert.equal(primitives.find(value => value.id === "furnace.cook.timer").kind, "timer");
assert.equal(primitives.find(value => value.id === "furnace.burn.timer").kind, "timer");
const unstyledPack = furnaceUiPack({ windows: [], entryPoints: [] }, containerId, furnace);
const validatableV4 = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...unstyledPack.windows[0], id: "test.furnace" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validatableV4, 4).windows.length, 1);
const validatable = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...pack.windows[0], id: "test.furnace" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validatable, 4).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validatable, 5).windows.length, 1);
assert.equal(validatable.windows[0].closeStyle.anchor, "top_right");
const flexible = furnaceUiPack({ windows: [], entryPoints: [] }, containerId, furnace, true, true).windows[0];
assert.equal(flexible.width, 1566);
assert.equal(flexible.height, 720);
const largeSlots = flexible.primitives.filter(value => value.kind === "item_slot");
assert(largeSlots.every(value => value.width === 140 && value.height === 140));
assert(largeSlots.every(value => value.x >= 0 && value.x + value.width <= flexible.width &&
  value.y >= 0 && value.y + value.height <= flexible.height));
assert.deepEqual(flexible.primitives.filter(value => value.containerKind === "furnace")
  .map(value => [value.slot, value.x, value.y]),
[[0, 1008, 100], [1, 1008, 338], [2, 1314, 100]]);
const validatedFlexible = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...flexible, id: "test.furnace.large" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validatedFlexible, 6).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validatedFlexible, 7).windows.length, 1);
const filled = furnaceUiPack({ windows: [], entryPoints: [] }, containerId, furnace,
  true, true, true).windows[0];
const arrow = filled.primitives.find(value => value.id === "furnace.arrow");
const fire = filled.primitives.find(value => value.id === "furnace.fire");
assert.equal(arrow.kind, "filled_image");
assert.equal(arrow.fillDirection, "left_to_right");
assert.equal(arrow.value, 2_000);
assert.equal(arrow.max, 10_000);
assert.equal(arrow.fillRate, 1_000);
assert.equal(fire.kind, "filled_image");
assert.equal(fire.fillDirection, "bottom_to_top");
assert.equal(fire.value, 3_000);
assert.equal(fire.fillRate, -1_000);
assert(!filled.primitives.some(value => value.kind === "timer" || value.id.endsWith(".idle")));
const validatedFilled = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...filled, id: "test.furnace.filled" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validatedFilled, 7).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validatedFilled, 8).windows.length, 1);
console.log("furnace UI slots, timers, and container binding passed");
