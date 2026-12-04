const { blocksById, itemsById, recipesByKey, contentHash, furnaceRecipesByInput, fuelsByItem, isVoxelEncodableBlockId } = require("../dist/content-registry");
const assert = require("node:assert/strict");
const { createHash } = require("node:crypto");
const { readFileSync, readdirSync } = require("node:fs");
const { resolve } = require("node:path");

const woodenPickaxe = itemsById.get(1101);
assert.deepEqual(
  { tool: woodenPickaxe.tool, miningSpeed: woodenPickaxe.miningSpeed, miningLevel: woodenPickaxe.miningLevel },
  { tool: "Pickaxe", miningSpeed: 2, miningLevel: 1 },
);

const ironOre = blocksById.get(13);
assert.deepEqual(
  { requiredTool: ironOre.requiredTool, effectiveTool: ironOre.effectiveTool, requiredMiningLevel: ironOre.requiredMiningLevel },
  { requiredTool: "Pickaxe", effectiveTool: "Pickaxe", requiredMiningLevel: 2 },
);

assert.equal(itemsById.get(501).miningSpeed, undefined, "Non-tool items must not carry mining stats");
assert.equal(isVoxelEncodableBlockId(255), true);
assert.equal(isVoxelEncodableBlockId(256), false, "Voxel block IDs must fit the low byte");
assert.equal(furnaceRecipesByInput.get(13)?.resultItemId, 1803, "Iron ore furnace recipe is missing");
assert.equal(furnaceRecipesByInput.get(18)?.resultItemId, 1804, "Gold ore furnace recipe is missing");
assert.equal(furnaceRecipesByInput.get(9)?.resultItemId, 11, "Sand furnace recipe is missing");
assert.equal(fuelsByItem.get(1802)?.burnTimeMs, 80000, "Coal fuel duration is missing");

for (const id of [12, 13, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46])
  assert.ok(blocksById.has(id), `Missing new block ${id}`);
for (const id of [609, 610, 611, 612, 613, 614, 615, 616, 1802, 1803, 1804, 1805, 1807])
  assert.ok(itemsById.has(id), `Missing new item ${id}`);
assert.equal(itemsById.get(1807).key, "minecraft:netherite_scrap");
assert.equal(itemsById.has(1900), false, "The standalone Meteor Shard item was removed");
assert.ok(itemsById.get(1103).miningLevel > itemsById.get(1102).miningLevel, "Iron pickaxe must exceed stone tier");
assert.ok(itemsById.get(503).attackDamage > itemsById.get(502).attackDamage, "Iron sword must exceed stone sword");
assert.deepEqual([609, 610, 611, 612].map(id => itemsById.get(id).armorSlot),
  ["Helmet", "Chestplate", "Leggings", "Boots"]);
assert.deepEqual([613, 614, 615, 616].map(id => itemsById.get(id).armorSlot),
  ["Helmet", "Chestplate", "Leggings", "Boots"]);
assert.deepEqual([613, 614, 615, 616].map(id => itemsById.get(id).armorMaterial),
  ["netherite", "netherite", "netherite", "netherite"]);
for (const id of [505, 1105, 1205, 1305, 1405, 613, 614, 615, 616])
  assert.equal([...recipesByKey.values()].some(recipe => recipe.result.itemId === id), false,
    `Netherite gear ${id} must have no recipe yet`);
for (const key of ["minecraft:spruce_planks_from_log", "minecraft:birch_planks_from_log",
  "minecraft:dark_oak_planks_from_log", "minecraft:iron_pickaxe", "minecraft:iron_sword",
  "minecraft:iron_helmet", "minecraft:iron_chestplate", "minecraft:iron_leggings", "minecraft:iron_boots"])
  assert.ok(recipesByKey.has(key), `Missing recipe ${key}`);
const contentRoot = resolve(__dirname, "../content");
const hash = createHash("sha256");
for (const relativePath of ["base-content.json", ...readdirSync(resolve(contentRoot, "Recipes")).filter(file => file.endsWith(".json")).sort().map(file => "Recipes/" + file), ...readdirSync(resolve(contentRoot, "LootTables")).filter(file => file.endsWith(".json")).sort().map(file => "LootTables/" + file), ...readdirSync(resolve(contentRoot, "Worldgen")).filter(file => file.endsWith(".json")).sort().map(file => "Worldgen/" + file), ...readdirSync(resolve(contentRoot, "Furnace")).filter(file => file.endsWith(".json")).sort().map(file => "Furnace/" + file)])
  hash.update(readFileSync(resolve(contentRoot, relativePath), "utf8").replace(/\r\n/g, "\n"));
assert.equal(contentHash, hash.digest("hex"), "Worldgen JSON must participate in the content contract hash");
console.log("Mining content definitions: OK");
