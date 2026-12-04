const assert = require("node:assert/strict");
const { raidLootContext, estimatedRaidLootValue } = require("../dist/raid-loot-analytics");
const { meteorScrapComponents, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");
const claim = { center: { x: 1, y: 2, z: 3 }, tier: "gold", ownerId: "victim",
  memberIds: ["friend"], breachedUntil: 9000 };
assert.equal(raidLootContext(undefined, "attacker", 5000, 5000), undefined);
assert.equal(raidLootContext(claim, "victim", 5000, 5000), undefined);
assert.equal(raidLootContext(claim, "friend", 5000, 5000), undefined);
assert.equal(raidLootContext(claim, "attacker", 9000, 5000), undefined);
assert.deepEqual(raidLootContext(claim, "attacker", 5000, 5000), {
  victim_id: "victim", core_tier: "gold", breach_id: "victim:1:2:3:9000",
  region_x: 1, region_y: 2, region_z: 3, time_since_breach_ms: 1000,
});
const listings = [{ itemId: 1802, count: 1, buyCoins: 0, sellCoins: 3 }];
const shard = { itemId: NETHERITE_SCRAP_ITEM_ID, count: 1, buyCoins: 0, sellCoins: 500 };
assert.equal(estimatedRaidLootValue(1802, 4, listings, shard), 12);
assert.equal(estimatedRaidLootValue(NETHERITE_SCRAP_ITEM_ID, 1, listings, shard,
  meteorScrapComponents()), 500);
assert.equal(estimatedRaidLootValue(NETHERITE_SCRAP_ITEM_ID, 1, listings, shard), 0);
assert.equal(estimatedRaidLootValue(99, 5, listings, shard), 0);
console.log("Raid loot analytics tests passed");
