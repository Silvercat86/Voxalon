const { startBreaking, completeBreaking, placeBlock } = require("../dist/application/block-service");
const assert = require("node:assert/strict");
const { PlayerInventory } = require("../dist/player-inventory");
const { enchantmentComponents } = require("../dist/enchantments");

const position = { x: 10, y: 20, z: 10 };
const voxels = new Map([["10,20,10", 5]]);
const key = value => `${value.x},${value.y},${value.z}`;
const runtime = {
  joined: true, lastAcceptedTransform: { clientTick: 1, x: 10, y: 20, z: 8, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 },
  lastBreakStartAt: 0, lastPlaceAt: 0, inventory: new PlayerInventory({ slots: [{ itemId: 5, count: 2 }] }),
};
const dependencies = {
  getVoxel: value => voxels.get(key(value)), setVoxel: (value, voxel) => voxels.set(key(value), voxel),
  getBlock: id => id === 5 ? { id: 5, key: "minecraft:oak_log", breakTime: 2 } : undefined,
  getItem: () => undefined, canModify: () => true, isInReach: () => true, intersectsPlayer: () => false,
  ensureChest: () => {}, takeChest: () => undefined, removeChest: () => {}, resolveLoot: () => [{ itemId: 5, count: 1 }],
};
let result = startBreaking(runtime, position, 100, dependencies);
if (result.kind !== "started") throw new Error("Valid start-break must be applied by block service");
result = completeBreaking(runtime, position, 10_000, dependencies);
if (result.kind !== "broken" || voxels.get(key(position)) !== 0 || result.drops[0].itemId !== 5)
  throw new Error("Block completion must mutate world and return authoritative drops");
result = placeBlock(runtime, { position, voxel: 5 }, 10_100, dependencies);
if (result.kind !== "placed" || voxels.get(key(position)) !== 5 || runtime.inventory.slot(0).count !== 1)
  throw new Error("Block placement must validate and consume inventory atomically");
result = placeBlock(runtime, { position: { x: 13, y: 20, z: 10 }, voxel: 5 }, 10_105, dependencies);
if (result.kind !== "placed") throw new Error("A queued valid placement must survive a short arrival burst");
const burstRuntime = {
  joined: true, lastAcceptedTransform: runtime.lastAcceptedTransform, lastBreakStartAt: 0,
  lastPlaceAt: 0, inventory: new PlayerInventory({ slots: [{ itemId: 5, count: 5 }] }),
};
for (let index = 0; index < 4; index++) {
  result = placeBlock(burstRuntime, { position: { x: 20 + index, y: 20, z: 10 }, voxel: 5 }, 20_000, dependencies);
  assert.equal(result.kind, "placed", "A bounded burst should be accepted after idle time");
}
result = placeBlock(burstRuntime, { position: { x: 24, y: 20, z: 10 }, voxel: 5 }, 20_000, dependencies);
assert.equal(result.code, "rate_limited", "A fifth same-time placement must be rejected");
result = placeBlock(burstRuntime, { position: { x: 24, y: 20, z: 10 }, voxel: 5 }, 20_025, dependencies);
assert.equal(result.kind, "placed", "The placement budget must refill without a permanent lockout");
let modificationAllowed = true;
dependencies.canModify = () => modificationAllowed;
result = startBreaking(runtime, position, 11_000, dependencies);
if (result.kind !== "started") throw new Error("Break should start before permission changes");
modificationAllowed = false;
result = completeBreaking(runtime, position, 20_000, dependencies);
if (result.kind !== "rejected" || voxels.get(key(position)) !== 5)
  throw new Error("Break completion must recheck current permissions");

const efficiencyPosition = { x: 14, y: 20, z: 10 };
voxels.set(key(efficiencyPosition), 5);
const ordinary = { itemId: 1104, count: 1 };
const enchanted = { itemId: 1104, count: 1,
  components: enchantmentComponents("minecraft:efficiency", 2) };
const efficiencyRuntime = {
  joined: true, lastAcceptedTransform: runtime.lastAcceptedTransform, lastBreakStartAt: 0,
  lastPlaceAt: 0, inventory: new PlayerInventory({ slots: [enchanted] }),
};
const efficiencyDependencies = { ...dependencies, canModify: () => true,
  getBlock: id => id === 5 ? { breakTime: 7, requiredTool: "Pickaxe", effectiveTool: "Pickaxe", requiredMiningLevel: 1 } : undefined,
  getItem: id => id === 1104 ? { tool: "Pickaxe", miningSpeed: 2, miningLevel: 1 } : undefined,
};
result = startBreaking(efficiencyRuntime, efficiencyPosition, 1000, efficiencyDependencies);
assert.equal(result.kind, "started");
result = completeBreaking(efficiencyRuntime, efficiencyPosition, 1200, efficiencyDependencies);
assert.equal(result.code, "too_fast", "Efficiency must not allow instant mining");
result = completeBreaking(efficiencyRuntime, efficiencyPosition, 1500, efficiencyDependencies);
assert.equal(result.kind, "broken", "Efficiency II should satisfy the faster 500 ms anti-cheat limit");

voxels.set(key(efficiencyPosition), 5);
efficiencyRuntime.inventory.swapExternal(0, ordinary);
result = startBreaking(efficiencyRuntime, efficiencyPosition, 2000, efficiencyDependencies);
assert.equal(result.kind, "started");
efficiencyRuntime.inventory.swapExternal(0, enchanted);
result = completeBreaking(efficiencyRuntime, efficiencyPosition, 2500, efficiencyDependencies);
assert.equal(result.code, "too_fast", "Swapping to Efficiency after start must not bypass the original limit");
result = completeBreaking(efficiencyRuntime, efficiencyPosition, 3800, efficiencyDependencies);
assert.equal(result.kind, "broken");

const instantPositions = [{ x: 15, y: 20, z: 10 }, { x: 16, y: 20, z: 10 }];
for (const instantPosition of instantPositions) voxels.set(key(instantPosition), 5);
const instantRuntime = {
  joined: true, lastAcceptedTransform: runtime.lastAcceptedTransform, lastBreakStartAt: 0,
  lastPlaceAt: 0, inventory: new PlayerInventory({ slots: [{ itemId: 1305, count: 1,
    components: enchantmentComponents("minecraft:efficiency", 4) }] }),
};
const instantDependencies = { ...dependencies, canModify: () => true,
  getBlock: id => id === 5 ? { breakTime: 0.75, effectiveTool: "Shovel" } : undefined,
  getItem: id => id === 1305 ? { tool: "Shovel", miningSpeed: 8, miningLevel: 4 } : undefined,
};
for (const instantPosition of instantPositions) {
  result = startBreaking(instantRuntime, instantPosition, 4000, instantDependencies);
  assert.equal(result.kind, "started", "Consecutive instant breaks must not hit a fixed start interval");
  result = completeBreaking(instantRuntime, instantPosition, 4000, instantDependencies);
  assert.equal(result.kind, "broken", "A valid one-tick Efficiency break may complete immediately");
}

voxels.set(key(instantPositions[0]), 5);
instantRuntime.inventory.swapExternal(0, { itemId: 1305, count: 1 });
result = startBreaking(instantRuntime, instantPositions[0], 4100, instantDependencies);
assert.equal(result.kind, "started");
instantRuntime.inventory.swapExternal(0, { itemId: 1305, count: 1,
  components: enchantmentComponents("minecraft:efficiency", 4) });
result = completeBreaking(instantRuntime, instantPositions[0], 4100, instantDependencies);
assert.equal(result.code, "too_fast", "Equipping Efficiency after an ordinary start cannot grant instant mining");

const doorPosition = { x: 12, y: 20, z: 10 };
const upperDoor = { x: 12, y: 21, z: 10 };
const doorRuntime = {
  joined: true, lastAcceptedTransform: runtime.lastAcceptedTransform, lastBreakStartAt: 0,
  lastPlaceAt: 0, inventory: new PlayerInventory({ slots: [{ itemId: 49, count: 1 }] }),
};
const doorDependencies = { ...dependencies, canModify: () => true,
  getBlock: id => id === 49 ? { id: 49, key: "minecraft:oak_door", breakTime: 0.5, placement: "horizontal_facing" } : undefined,
  resolveLoot: () => [{ itemId: 49, count: 1 }],
};
result = placeBlock(doorRuntime, { position: doorPosition, voxel: 49 | (2 << 8) }, 100, doorDependencies);
assert.equal(result.kind, "placed");
assert.deepEqual(result.pairedDoor, { position: upperDoor, voxel: 49 | (6 << 8) });
assert.equal(voxels.get(key(upperDoor)), 49 | (6 << 8));
assert.equal(doorRuntime.inventory.slot(0).count, 0);
result = startBreaking(doorRuntime, upperDoor, 200, doorDependencies);
assert.equal(result.kind, "started");
result = completeBreaking(doorRuntime, upperDoor, 2000, doorDependencies);
assert.equal(result.kind, "broken");
assert.deepEqual(result.pairedDoor, doorPosition);
assert.equal(voxels.get(key(doorPosition)), 0);
assert.equal(voxels.get(key(upperDoor)), 0);
assert.deepEqual(result.drops, [{ itemId: 49, count: 1 }]);
console.log("Block application service: OK");
