const assert = require("node:assert/strict");
const { validateSpawn, validateExactSpawn, resolveRandomSurfaceSpawn } = require("../dist/spawn-validation");

const policy = {
  spawnX: 800, spawnY: 100, spawnZ: 800,
  safeRadius: 0, borderRadius: 784,
  minimumX: 16, maximumX: 1584, minimumZ: 16, maximumZ: 1584, minimumY: 0, maximumY: 127,
};

function terrainAt(surfaceY, occupied = []) {
  const blocks = new Map(occupied.map(([y, voxel]) => [y, voxel]));
  blocks.set(surfaceY, 2);
  return { getResolvedVoxel: ({ y }) => blocks.get(y) ?? 0 };
}

const valid = validateSpawn(terrainAt(60), policy);
assert.deepEqual(valid, { surfaceY: 60, dropDistance: 39 });
assert.throws(() => validateSpawn(terrainAt(60, [[100, 2]]), policy), /intersects terrain/);
assert.throws(() => validateSpawn(terrainAt(20), policy, 32), /no terrain within 32 blocks/);
assert.throws(() => validateSpawn(terrainAt(60), { ...policy, spawnX: 1 }), /outside the configured world border/);

const surfaces = new Map([["0,90,0", 6], ["0,89,0", 2], ["10,60,0", 2]]);
const randomSpawn = resolveRandomSurfaceSpawn(
  { getResolvedVoxel: ({ x, y, z }) => surfaces.get(`${x},${y},${z}`) ?? 0 },
  { ...policy, spawnX: 0, spawnZ: 0, minimumX: -16, maximumX: 16, minimumZ: -16, maximumZ: 16 },
  blockId => blockId === 2,
  (() => { const values = [0, 0, 0, 1]; return () => values.shift() ?? 0; })(),
  10,
  2,
);
assert.deepEqual(randomSpawn, { x: 10, y: 61, z: 0, surfaceY: 60, dropDistance: 0 });

validateExactSpawn(terrainAt(60), { ...policy, spawnY: 61 }, id => id === 2);
validateExactSpawn(terrainAt(60), { ...policy, spawnX: 800.5, spawnY: 61, spawnZ: 800.5 }, id => id === 2);
assert.throws(() => validateExactSpawn(terrainAt(60, [[61, 2]]), { ...policy, spawnY: 61 }, id => id === 2),
  /intersects terrain/);
assert.throws(() => validateExactSpawn(terrainAt(60), { ...policy, spawnY: 62 }, id => id === 2),
  /no safe floor/);

console.log("Spawn terrain, clearance and border validation: OK");
