const assert = require("node:assert/strict");
const { PlayerInventory } = require("../dist/player-inventory");
const { performShopTransaction } = require("../dist/application/shop-service");
const { meteorShardTraderListing } = require("../dist/shop-catalog");
const { meteorScrapComponents, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");

const listing = { id: "coal", itemId: 1802, count: 1, buyCoins: 6, buyRubies: 0, sellCoins: 1 };
const listings = new Map([[listing.id, listing]]);
const runtime = {
  joined: true, lifeState: "alive", inventory: new PlayerInventory(), coins: 12, rubies: 0, lastShopAt: 0,
};

let result = performShopTransaction(runtime, { listingId: "coal", mode: "buy" }, 100, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.coins, 6);
assert.equal(runtime.inventory.slot(0).itemId, 1802);

result = performShopTransaction(runtime, { listingId: "coal", mode: "buy" }, 150, listings);
assert.equal(result.kind, "rejected");
assert.equal(result.code, "rate_limited");

result = performShopTransaction(runtime, { listingId: "coal", mode: "sell", quantity: 1 }, 250, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.coins, 7);
assert.equal(runtime.inventory.slot(0).itemId, 0);

runtime.inventory.add(1802, 64);
result = performShopTransaction(runtime, { listingId: "coal", mode: "sell", quantity: 64 }, 400, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.inventory.count(1802), 0);
assert.equal(runtime.coins, 71);

runtime.inventory.add(1802, 70);
result = performShopTransaction(runtime, { listingId: "coal", mode: "sell", quantity: 0 }, 550, listings);
assert.equal(result.kind, "applied");
assert.equal(runtime.inventory.count(1802), 0);
assert.equal(runtime.coins, 141);

const poorRuntime = {
  joined: true, lifeState: "alive", inventory: new PlayerInventory(), coins: 1, rubies: 0, lastShopAt: 0,
};
result = performShopTransaction(poorRuntime, { listingId: "coal", mode: "buy", quantity: 1 }, 700, listings);
assert.equal(result.kind, "rejected");
assert.equal(result.code, "conflict");
assert.equal(poorRuntime.coins, 1, "Rejected purchases must not change the balance");

result = performShopTransaction(runtime, { listingId: "coal", mode: "sell", quantity: 12 }, 800, listings);
assert.equal(result.kind, "rejected");
assert.equal(result.code, "invalid_state");

const shard = meteorShardTraderListing;
const shardRuntime = { joined: true, lifeState: "alive", inventory: new PlayerInventory(), coins: 0, rubies: 0, lastShopAt: 0 };
shardRuntime.inventory.add(NETHERITE_SCRAP_ITEM_ID, 1, meteorScrapComponents());
result = performShopTransaction(shardRuntime, { listingId: "meteor_shard", mode: "sell" }, 100, new Map([["meteor_shard", shard]]));
assert.equal(result.kind, "rejected", "Meteor Shard sale requires authorization from the Spawn buyer UI");
assert.equal(shardRuntime.inventory.count(NETHERITE_SCRAP_ITEM_ID, meteorScrapComponents()), 1);
assert.equal(shardRuntime.coins, 0);
shardRuntime.inventory.add(NETHERITE_SCRAP_ITEM_ID, 1);
result = performShopTransaction(shardRuntime, { listingId: "meteor_shard", mode: "sell" }, 250,
  new Map([["meteor_shard", shard]]), true);
assert.equal(result.kind, "applied");
assert.equal(shardRuntime.inventory.count(NETHERITE_SCRAP_ITEM_ID, meteorScrapComponents()), 0);
assert.equal(shardRuntime.inventory.count(NETHERITE_SCRAP_ITEM_ID), 1,
  "Ordinary scrap must remain after selling the Meteor trophy");

console.log("Shop application service: OK");
