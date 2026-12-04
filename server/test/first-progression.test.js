const { PlayerInventory } = require("../dist/player-inventory");
const { performCraft } = require("../dist/application/crafting-service");
const { startBreaking, completeBreaking, placeBlock } = require("../dist/application/block-service");
const { blocksById, itemsById, recipesByKey } = require("../dist/content-registry");
const { resolveBlockLoot } = require("../dist/block-loot");

const position = (x, y = 20, z = 10) => ({ x, y, z });
const key = value => `${value.x},${value.y},${value.z}`;
const voxels = new Map();
const runtime = {
  joined: true,
  lifeState: "alive",
  lastCraftAt: 0,
  lastBreakStartAt: 0,
  lastPlaceAt: 0,
  lastAcceptedTransform: { clientTick: 1, x: 10, y: 20, z: 8, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 },
  // Fresh production starter inventory: logs only, no tool/dev loadout.
  inventory: new PlayerInventory({ slots: [{ itemId: 5, count: 4 }] }),
};
const dependencies = {
  getVoxel: value => voxels.get(key(value)),
  setVoxel: (value, voxel) => voxels.set(key(value), voxel),
  getBlock: id => blocksById.get(id),
  getItem: id => itemsById.get(id),
  canModify: () => true,
  isInReach: () => true,
  intersectsPlayer: () => false,
  ensureChest: () => {},
  takeChest: () => undefined,
  removeChest: () => {},
  resolveLoot: voxel => resolveBlockLoot(voxel).map(drop => ({ itemId: drop.itemId, count: drop.count })),
};
function select(itemId) {
  const slot = runtime.inventory.snapshot().slots.findIndex(item => item.itemId === itemId && item.count > 0);
  if (slot < 0 || !runtime.inventory.selectHotbarSlot(slot)) throw new Error(`Expected item ${itemId} in hotbar`);
}
function craft(recipeId, count, now, station = "inventory") {
  const result = performCraft(runtime, { recipeId, count, station }, now, recipesByKey);
  if (result.kind !== "applied") throw new Error(`Craft failed for ${recipeId}: ${result.message}`);
}
function mine(blockPosition, now) {
  const started = startBreaking(runtime, blockPosition, now, dependencies);
  if (started.kind !== "started") throw new Error(`Could not start mining: ${started.message}`);
  const completed = completeBreaking(runtime, blockPosition, now + 100_000, dependencies);
  if (completed.kind !== "broken") throw new Error(`Could not complete mining: ${completed.message}`);
  for (const drop of completed.drops) if (runtime.inventory.add(drop.itemId, drop.count, drop.components) === null)
    throw new Error("Fresh inventory unexpectedly had no room for mined loot");
  return completed;
}

craft("minecraft:oak_planks_from_log", 4, 100);
craft("minecraft:stick", 2, 300);
craft("minecraft:wooden_pickaxe", 1, 500, "inventory");
select(1101);
for (let index = 0; index < 3; index++) {
  const stonePosition = position(20 + index);
  voxels.set(key(stonePosition), 2);
  mine(stonePosition, 2_000 + index * 200_000);
}
craft("minecraft:stone_pickaxe", 1, 700_000, "inventory");
select(1102);
const coalPosition = position(30);
voxels.set(key(coalPosition), 12);
const coal = mine(coalPosition, 800_000);
if (!coal.drops.some(drop => drop.itemId === 1802) || !runtime.inventory.snapshot().slots.some(item => item.itemId === 1802 && item.count > 0))
  throw new Error("Stone pickaxe must reach the first valuable resource");
console.log("Fresh-account progression to coal without dev loadout: OK");
