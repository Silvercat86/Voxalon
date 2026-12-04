const assert = require("node:assert/strict");
const { chestUiPack, chestWindowId } = require("../dist/application/chest-ui");
const { validatePrimitiveUiPack, compatiblePrimitiveUiPack } = require("../dist/application/primitive-ui-pack");

const containerId = 0xfedcba98;
const pack = chestUiPack({ windows: [], entryPoints: [] }, containerId, 18, true);
assert.equal(chestUiPack({ windows: [], entryPoints: [] }, containerId, 18)
  .windows[0].closeStyle, undefined);
assert.equal(pack.windows.length, 1);
assert.equal(pack.windows[0].id, chestWindowId);
assert.equal(pack.windows[0].width, 1240);
assert.equal(pack.windows[0].height, 550);
const primitives = pack.windows[0].primitives;
const slots = primitives.filter(value => value.kind === "item_slot");
assert.equal(slots.length, 42);
assert(slots.every(value => value.width === 96 && value.height === 96));
assert(slots.every(value => value.x >= 0 && value.x + value.width <= pack.windows[0].width &&
  value.y >= 0 && value.y + value.height <= pack.windows[0].height));
assert.deepEqual(slots.filter(value => value.containerKind === "player_inventory")
  .map(value => value.slot).sort((a, b) => a - b), Array.from({ length: 24 }, (_, index) => index));
assert.deepEqual(slots.filter(value => value.containerKind === "chest")
  .map(value => value.slot), Array.from({ length: 18 }, (_, index) => index));
assert(slots.filter(value => value.containerKind === "chest")
  .every(value => value.containerId === containerId));
const inventorySlots = slots.filter(value => value.containerKind === "player_inventory" && value.slot >= 6);
const chestSlots = slots.filter(value => value.containerKind === "chest");
const inventoryLeft = Math.min(...inventorySlots.map(value => value.x));
const inventoryRight = Math.max(...inventorySlots.map(value => value.x + value.width));
const chestLeft = Math.min(...chestSlots.map(value => value.x));
const chestRight = Math.max(...chestSlots.map(value => value.x + value.width));
assert.equal(inventoryLeft, chestLeft - inventoryRight);
assert.equal(inventoryLeft, pack.windows[0].width - chestRight);
const validated = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...pack.windows[0], id: "test.chest" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validated, 3).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validated, 4).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validated, 5).windows.length, 1);
assert.equal(validated.windows[0].closeStyle.anchor, "top_right");
assert.equal(validated.windows[0].titleStyle.hidden, true);
const flexible = chestUiPack({ windows: [], entryPoints: [] }, containerId, 18, true, true).windows[0];
assert.equal(flexible.width, 1820);
assert.equal(flexible.height, 720);
const largeSlots = flexible.primitives.filter(value => value.kind === "item_slot");
assert(largeSlots.every(value => value.width === 140 && value.height === 140));
assert(largeSlots.every(value => value.x >= 0 && value.x + value.width <= flexible.width &&
  value.y >= 0 && value.y + value.height <= flexible.height));
const largeInventory = largeSlots.filter(value => value.containerKind === "player_inventory" && value.slot >= 6);
const largeChest = largeSlots.filter(value => value.containerKind === "chest");
assert.equal(Math.min(...largeInventory.map(value => value.x)), 36);
assert.equal(Math.min(...largeChest.map(value => value.x)) -
  Math.max(...largeInventory.map(value => value.x + value.width)), 28);
const validatedFlexible = validatePrimitiveUiPack({ format: 1,
  windows: [{ ...flexible, id: "test.chest.large" }], entryPoints: [] });
assert.equal(compatiblePrimitiveUiPack(validatedFlexible, 6).windows.length, 0);
assert.equal(compatiblePrimitiveUiPack(validatedFlexible, 7).windows.length, 1);
console.log("chest UI slots and full uint container address passed");
