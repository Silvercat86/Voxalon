const assert = require("node:assert/strict");
const { loadTutorialPack } = require("../dist/tutorial-pack");

const pack = loadTutorialPack();
assert.equal(pack.tutorialHintI18n.ru, "H — курсор");
for (const id of ["move", "resource", "sell", "core"]) {
  const step = pack.steps.find(entry => entry.id === id);
  assert.ok(step.mobileTextI18n?.ru && step.mobileTextI18n?.en,
    `mobile controls need their own ${id} instructions`);
}
const core = pack.steps.find(step => step.id === "core");
assert.ok(pack.version >= 3, "changing the mining goal must reset versioned client progress");
const resource = pack.steps.find(step => step.id === "resource");
assert.equal(resource.condition, "inventory_item");
assert.deepEqual(resource.itemIds, [1802], "only coal should complete the mining goal");
assert.equal(resource.amount, 1);
const sell = pack.steps.find(step => step.id === "sell");
assert.equal(sell.windowId, "shop.sell");
assert.equal(sell.listingId, "coal", "the next goal should sell the mined coal");
assert.equal(core.condition, "inventory_region_core", "any valid tagged Core should satisfy the purchase step");
assert.equal(core.amount, 1);
assert.equal(pack.steps.find(step => step.id === "place_core").condition, "region_created",
  "placement still waits for the authoritative server confirmation");
console.log("Current tutorial coal and Core progression: OK");
