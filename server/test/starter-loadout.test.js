const assert = require("node:assert/strict");
const { defaultStarterItems, defaultTestLoadout } = require("../dist/starter-loadout");
const { dynamiteTier } = require("../dist/dynamite-profile");
const { PlayerInventory } = require("../dist/player-inventory");
const { InventoryStore } = require("../dist/inventory-store");
const { PlayerStateStore } = require("../dist/player-state-store");
const { hasEnchantmentGlint } = require("../dist/item-tags");
const { mkdtemp, realpath, rm } = require("node:fs/promises");
const { tmpdir } = require("node:os");
const { dirname, join } = require("node:path");

const expectedIds = [1102, 502, 1702];

assert.deepEqual(defaultStarterItems.map(item => item.itemId), expectedIds);
assert.deepEqual(defaultStarterItems.map(item => item.slot), expectedIds.map((_, slot) => slot));
assert.deepEqual(defaultStarterItems.map(item => item.count), [1, 1, 16]);
assert.deepEqual(defaultTestLoadout.map(item => item.slot), defaultTestLoadout.map((_, slot) => slot));
assert.deepEqual(defaultTestLoadout.slice(0, 6).map(item => item.itemId), [1105, 1105, 51, 51, 505, 505]);
assert.deepEqual(defaultTestLoadout.slice(0, 6).map(item => hasEnchantmentGlint(item.components)),
  [false, true, false, true, false, true]);
assert.deepEqual(defaultTestLoadout.slice(7, 15).map(item => item.itemId), [613, 614, 615, 616, 613, 614, 615, 616]);
assert.deepEqual(defaultTestLoadout.slice(7, 15).map(item => hasEnchantmentGlint(item.components)),
  [false, false, false, false, true, true, true, true]);
assert.deepEqual(defaultTestLoadout.slice(15, 18).map(item => dynamiteTier(item.itemId, item.components)),
  ["normal", "white", "black"]);
assert.deepEqual(defaultTestLoadout.slice(18).map(item => item.itemId),
  [1205, 1205, 1305, 1305, 1405, 1405]);
assert.deepEqual(defaultTestLoadout.slice(18).map(item => hasEnchantmentGlint(item.components)),
  [false, true, false, true, false, true]);
const testInventory = new PlayerInventory();
assert.equal(testInventory.grant(defaultTestLoadout), true);
assert.deepEqual(testInventory.snapshot().slots.slice(0, 6).map(slot => [slot.itemId, slot.count]),
  [[1105, 1], [1105, 1], [51, 64], [51, 64], [505, 1], [505, 1]]);

(async () => {
  const directory = await mkdtemp(join(tmpdir(), "starter-loadout-"));
  try {
    const store = new InventoryStore(directory, defaultTestLoadout);
    const states = new PlayerStateStore(join(directory, "states"), store);
    const first = await states.load("test-player");
    assert.equal(first.inventory.selectHotbarSlot(15), false);
    assert.equal(first.inventory.selectHotbarSlot(2), true);
    assert.ok(first.inventory.consumeSelected(51));
    assert.equal(first.inventory.selectHotbarSlot(0), true);
    assert.equal(first.inventory.slot(15).count, 64);
    await states.save("test-player", first);
    const second = await states.load("test-player");
    assert.equal(second.inventory.slot(2).count, 63, "Rejoining must not refill spent starter blocks");
  } finally {
    if (dirname(await realpath(directory)) !== await realpath(tmpdir()))
      throw new Error("Refusing to remove a directory outside the temporary root");
    await rm(directory, { recursive: true, force: true });
  }
  console.log("Default starter loadout is granted once: OK");
})().catch(error => { console.error(error); process.exitCode = 1; });
