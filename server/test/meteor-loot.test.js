const assert = require("node:assert/strict");
const { generateMeteorChestLoot, rollMeteorCategory, METEOR_LOOT_CATEGORIES } = require("../dist/meteor-loot.js");
const { maximumStackForItem } = require("../dist/content-registry.js");
const { dynamiteTier } = require("../dist/dynamite-profile.js");
const { enchantmentLevel } = require("../dist/enchantments.js");
const { validateItemComponents } = require("../dist/item-tags.js");
const { isMeteorScrap } = require("../dist/meteor-scrap.js");
const { regionCoreTier } = require("../dist/region-core-item.js");

function seededRandom(start) {
  let seed = start;
  return () => ((seed = (1664525 * seed + 1013904223) >>> 0) / 2 ** 32);
}

const toolIds = new Set([503, 504, 505, 1103, 1104, 1105, 1203, 1204, 1205,
  1303, 1304, 1305]);
const armorIds = new Set([605, 606, 607, 608, 609, 610, 611, 612, 613, 614, 615, 616]);
function categoryOf(item) {
  if ([12, 13, 18, 19].includes(item.itemId)) return "ore";
  if ([1802, 1803, 1804, 1805].includes(item.itemId)) return "resource";
  if (toolIds.has(item.itemId)) return "tool";
  if (armorIds.has(item.itemId)) return "armor";
  if (item.itemId === 50) return "dynamite";
  if (item.itemId === 16) return "obsidian";
  if ([1701, 1702, 1705, 1707].includes(item.itemId)) return "food";
  if (regionCoreTier(item.itemId, item.components)) return "region";
  throw new Error(`Unexpected Meteor loot ${item.itemId}`);
}

const random = seededRandom(61234);
const categories = Object.fromEntries(METEOR_LOOT_CATEGORIES.map(category => [category, 0]));
const trophySlots = Array(18).fill(0);
let emptySlots = 0, totalSlots = 0;
for (let chest = 0; chest < 5000; chest++) {
  const slots = generateMeteorChestLoot(random);
  assert.equal(slots.length, 18);
  const trophies = slots.map((item, slot) => ({ item, slot })).filter(({ item }) =>
    isMeteorScrap(item.itemId, item.components));
  assert.equal(trophies.length, 1);
  assert.equal(trophies[0].item.count, 1);
  trophySlots[trophies[0].slot]++;
  for (const item of slots) {
    totalSlots++;
    if (item.itemId === 0) {
      assert.equal(item.count, 0);
      emptySlots++;
      continue;
    }
    assert.ok(item.count >= 1 && item.count <= maximumStackForItem(item.itemId));
    validateItemComponents(item.components);
    if (!isMeteorScrap(item.itemId, item.components)) categories[categoryOf(item)]++;
  }
}
assert.ok(emptySlots / totalSlots > .175 && emptySlots / totalSlots < .205);
const averageCategory = Object.values(categories).reduce((sum, value) => sum + value, 0) / 8;
for (const value of Object.values(categories))
  assert.ok(Math.abs(value - averageCategory) < averageCategory * .1,
    `Category distribution is uneven: ${JSON.stringify(categories)}`);
for (const value of trophySlots)
  assert.ok(Math.abs(value - 5000 / 18) < 5000 / 18 * .2,
    `Trophy slot distribution is uneven: ${trophySlots}`);

const rarityRandom = seededRandom(8976);
function counts(category, key) {
  const result = new Map();
  for (let index = 0; index < 12000; index++) {
    const item = rollMeteorCategory(category, rarityRandom);
    const id = key(item);
    result.set(id, (result.get(id) ?? 0) + 1);
  }
  return result;
}
const oreCounts = counts("ore", item => item.itemId);
assert.ok(oreCounts.get(12) > oreCounts.get(13) && oreCounts.get(13) > oreCounts.get(18) &&
  oreCounts.get(18) > oreCounts.get(19));
const resourceCounts = counts("resource", item => item.itemId);
assert.ok(resourceCounts.get(1802) > resourceCounts.get(1803) &&
  resourceCounts.get(1803) > resourceCounts.get(1804) && resourceCounts.get(1804) > resourceCounts.get(1805));
const regionCounts = counts("region", item => regionCoreTier(item.itemId, item.components));
assert.ok(regionCounts.get("gold") > regionCounts.get("diamond") &&
  regionCounts.get("diamond") > regionCounts.get("netherite"));
const dynamiteCounts = counts("dynamite", item => dynamiteTier(item.itemId, item.components));
assert.ok(dynamiteCounts.get("normal") > dynamiteCounts.get("white") &&
  dynamiteCounts.get("white") > dynamiteCounts.get("black"));
const armorCounts = counts("armor", item => enchantmentLevel(item.components, "minecraft:protection"));
assert.ok(armorCounts.get(2) > armorCounts.get(4));
assert.ok(counts("obsidian", item => item.count).size > 8);
console.log("Meteor loot slot spread, categories, counts and rarity: OK");
