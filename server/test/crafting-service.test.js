const { performCraft } = require("../dist/application/crafting-service");
const { PlayerInventory } = require("../dist/player-inventory");

const recipe = { key: "minecraft:test", station: "crafting_table", ingredients: [{ itemId: 2, count: 2 }], result: { itemId: 5, count: 1 } };
const runtime = { joined: true, lifeState: "alive", lastCraftAt: 0, inventory: new PlayerInventory({ slots: [{ itemId: 2, count: 4 }] }) };
let result = performCraft(runtime, { recipeId: recipe.key, station: "inventory", count: 1 }, 100, new Map([[recipe.key, recipe]]));
if (result.kind !== "applied" || runtime.inventory.slot(0).count !== 2) throw new Error("Crafting-table recipe must work without a nearby table");
result = performCraft(runtime, { recipeId: recipe.key, station: "inventory", count: 1 }, 150, new Map([[recipe.key, recipe]]));
if (result.kind !== "rejected" || result.code !== "rate_limited") throw new Error("Craft cooldown must be an explicit rejection");
runtime.lifeState = "dead";
result = performCraft(runtime, { recipeId: recipe.key, station: "inventory", count: 1 }, 300, new Map([[recipe.key, recipe]]));
if (result.kind !== "rejected" || result.code !== "invalid_state") throw new Error("Dead players must not craft");
runtime.lifeState = "alive";
const freeCoreRecipe = { key: "game:free_core", ingredients: [{ itemId: 1804, count: 9 }], result: { itemId: 47, count: 1 } };
result = performCraft(runtime, { recipeId: freeCoreRecipe.key, count: 1 }, 400, new Map([[freeCoreRecipe.key, freeCoreRecipe]]));
if (result.kind !== "rejected") throw new Error("Custom recipes must not bypass Region Core purchase");
console.log("Crafting application service: OK");
