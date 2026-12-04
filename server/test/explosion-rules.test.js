const assert = require("node:assert/strict");
const { calculateExplosion, calculateExplosionImpact, hasDirectBlastLine, isRegionCoreHit } = require("../dist/explosion-rules");
const { EXPLOSION_PROFILES } = require("../dist/dynamite-profile");
const { blocksById } = require("../dist/content-registry");

const key = value => `${value.x},${value.y},${value.z}`;
const voxels = new Map();
const core = { x: 2, y: 20, z: 0 };
const stone = { x: 0, y: 20, z: 1 };
const wood = { x: 0, y: 21, z: 0 };
const obsidian = { x: 1, y: 20, z: 0 };
voxels.set(key(core), 47);
voxels.set(key(stone), 2);
voxels.set(key(wood), 7);
voxels.set(key(obsidian), 16);
const world = {
  voxelAt: position => voxels.get(key(position)),
  blockById: id => ({ 2: { category: "Solid", blastResistance: 3 },
    7: { category: "Solid", blastResistance: 1 },
    16: { category: "Solid", blastResistance: 100 },
    47: { category: "Solid", blastResistance: 1 } })[id],
  isActiveClaimCore: position => key(position) === key(core),
};
const center = { x: .5, y: 20.5, z: .5 };
assert.equal(hasDirectBlastLine(world, center, core), false);
assert.equal(isRegionCoreHit(world, center, core), false, "An obstructed TNT blast must not damage Core HP");
let destroyed = calculateExplosion(world, center);
assert.equal(destroyed.some(position => key(position) === key(core)), false, "Obsidian must shield the core");
assert.equal(destroyed.some(position => key(position) === key(obsidian)), false, "Obsidian must resist the blast");
assert.equal(calculateExplosion(world, center, EXPLOSION_PROFILES.white)
  .some(position => key(position) === key(obsidian)), false, "White TNT must still respect obsidian resistance");
assert.equal(calculateExplosion(world, center, EXPLOSION_PROFILES.black)
  .some(position => key(position) === key(obsidian)), true, "Black TNT must pierce nearby obsidian");
assert.equal(destroyed.some(position => key(position) === key(wood)), true, "Wood should be blast-vulnerable");
assert.equal(destroyed.some(position => key(position) === key(stone)), true, "Nearby stone should be blast-vulnerable");
voxels.delete(key(obsidian));
assert.equal(hasDirectBlastLine(world, center, core), true);
assert.equal(isRegionCoreHit(world, center, core), true, "A close, direct TNT blast damages Core HP");
destroyed = calculateExplosion(world, center);
assert.equal(destroyed.some(position => key(position) === key(core)), false, "A Region Core is never destroyed by TNT");
assert.equal(isRegionCoreHit(world, { x: -5, y: 20.5, z: .5 }, core), false, "A distant TNT blast does not damage Core HP");
assert.equal(calculateExplosion(world, { x: -5, y: 20.5, z: .5 }).some(position => key(position) === key(core)), false,
  "Distant blast must not destroy the core");
const nearImpact = calculateExplosionImpact(center, { x: 1.5, y: 20.5, z: .5 }, true);
assert.ok(nearImpact.damage > 1);
assert.ok(nearImpact.knockbackX > 0);
assert.equal(calculateExplosionImpact(center, { x: 1.5, y: 20.5, z: .5 }, false), undefined,
  "Solid cover must shield a player from explosion damage");
assert.equal(calculateExplosionImpact(center, { x: 20, y: 20.5, z: .5 }, true), undefined,
  "Players outside blast radius must not be damaged");
const ground = {
  voxelAt: position => position.y <= 0 ? 2 : 0,
  blockById: () => ({ category: "Solid", blastResistance: 3 }),
  isActiveClaimCore: () => false,
};
const groundCenter = { x: .5, y: 1.5, z: .5 };
const normalCrater = calculateExplosion(ground, groundCenter, EXPLOSION_PROFILES.normal);
const whiteCrater = calculateExplosion(ground, groundCenter, EXPLOSION_PROFILES.white);
const blackCrater = calculateExplosion(ground, groundCenter, EXPLOSION_PROFILES.black);
assert.ok(normalCrater.length > 0, "Normal TNT must make a crater");
assert.ok(whiteCrater.length > normalCrater.length, "White TNT must make a larger crater");
assert.deepEqual(blackCrater, normalCrater, "Black TNT must keep the normal crater in ordinary stone");
assert.deepEqual(calculateExplosion(ground, groundCenter, EXPLOSION_PROFILES.normal), normalCrater,
  "Explosion shape must be deterministic for one center and terrain snapshot");
const layeredGround = {
  voxelAt: position => position.y > 0 ? 0 : position.y === 0 ? 3 : position.y >= -3 ? 4 : 2,
  blockById: id => blocksById.get(id),
  isActiveClaimCore: () => false,
};
const layeredCrater = calculateExplosion(layeredGround, groundCenter, EXPLOSION_PROFILES.normal);
const layeredBlackCrater = calculateExplosion(layeredGround, groundCenter, EXPLOSION_PROFILES.black);
assert.ok(layeredCrater.some(position => position.y <= -2),
  "Ordinary TNT must cut through multiple grass and dirt layers, not just remove the surface");
assert.deepEqual(layeredBlackCrater, layeredCrater,
  "Black TNT must keep the ordinary crater even with vanilla stone resistance");
assert.equal(blocksById.get(16).blastResistance, 1200);
assert.equal(blocksById.get(4).blastResistance, 0.5);
console.log("Explosion resistance and pre-blast core shielding: OK");
