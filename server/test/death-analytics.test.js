const assert = require("node:assert/strict");
const { deathAnalyticsPayload } = require("../dist/death-analytics");
const { meteorScrapComponents, isMeteorScrap, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");

const payload = deathAnalyticsPayload({
  cause: "pvp", killerId: "attacker", victimId: "victim", hadMeteorShard: true,
  drops: [{ itemId: NETHERITE_SCRAP_ITEM_ID, count: 1, components: meteorScrapComponents() },
    { itemId: 1805, count: 2 }, { itemId: 17, count: 1 }],
  sellPrice: drop => isMeteorScrap(drop.itemId, drop.components) ? 500 : drop.itemId === 1805 ? 100 : 0,
  zone: "meteor", position: { x: 10.6, y: 20.2, z: 30.4 }, timeSinceJoinMs: 45000,
});
assert.deepEqual(payload, {
  cause: "pvp", pvp: true, killer_id: "attacker", had_meteor_shard: true,
  dropped_stack_count: 3, approximate_drop_value: 700, zone: "meteor",
  x: 11, y: 20, z: 30, time_since_join_ms: 45000,
});
assert.equal(deathAnalyticsPayload({ ...{
  cause: "tnt", killerId: "victim", victimId: "victim", hadMeteorShard: false, drops: [],
  sellPrice: () => 0, zone: "wilderness", position: { x: 0, y: 0, z: 0 }, timeSinceJoinMs: 0,
} }).pvp, false);
console.log("Authoritative death context and drop-value summary: OK");
