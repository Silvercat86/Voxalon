const { recipesByKey } = require("../dist/content-registry");
if (recipesByKey.has("game:temporary_obsidian_from_stone") ||
    [...recipesByKey.values()].some(recipe => recipe.result.itemId === 16))
  throw new Error("Obsidian must not be obtainable by crafting");
if (recipesByKey.has("minecraft:gold_block") || recipesByKey.has("minecraft:diamond_block"))
  throw new Error("Region Core must not be obtainable by crafting");
for (const key of ["minecraft:oak_planks_from_log", "minecraft:stick", "minecraft:chest", "minecraft:wooden_pickaxe", "minecraft:stone_pickaxe"])
  if (!recipesByKey.has(key)) throw new Error(`Missing first-progression recipe ${key}`);
if (recipesByKey.get("minecraft:wooden_pickaxe").station !== "inventory" || recipesByKey.get("minecraft:stone_pickaxe").result.itemId !== 1102)
  throw new Error("Tool progression recipe is invalid");
for (const [key, source, result] of [
  ["minecraft:spruce_planks_from_log", 20, 21],
  ["minecraft:birch_planks_from_log", 23, 24],
  ["minecraft:dark_oak_planks_from_log", 26, 27],
]) {
  const recipe = recipesByKey.get(key);
  if (recipe?.station !== "inventory" || recipe.ingredients[0].itemId !== source || recipe.result.itemId !== result || recipe.result.count !== 4)
    throw new Error(`Invalid wood conversion recipe ${key}`);
}
for (const key of ["minecraft:iron_pickaxe", "minecraft:iron_axe", "minecraft:iron_shovel", "minecraft:iron_sword",
  "minecraft:iron_helmet", "minecraft:iron_chestplate", "minecraft:iron_leggings", "minecraft:iron_boots"])
  if (recipesByKey.get(key)?.station !== "inventory") throw new Error(`${key} must be craftable without a table`);
console.log("Minimal survival progression recipes: OK");
