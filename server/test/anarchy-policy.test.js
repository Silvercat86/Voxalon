const { canDamage, canModifyBlock, canPlaceClaim, isInSafeZone, isWithinWorldBorder, worldPolicy } = require("../dist/anarchy-policy");
const { playerSpawn, setPlayerSpawn } = require("../dist/player-spawn");
const policy = { spawnX: 0, spawnY: 20, spawnZ: 0, safeRadius: 10, borderRadius: 100 };
if (canDamage({ x: 0, z: 0 }, { x: 20, z: 0 }, policy)) throw new Error("Safe-zone PvP was allowed");
if (!isInSafeZone({ x: 10, z: 10 }, policy) || isInSafeZone({ x: 11, z: 10 }, policy))
  throw new Error("PvP safe zone must be a square with the radius as its half-side");
if (canModifyBlock({ x: 20, z: 0 }, { x: 0, z: 0 }, policy)) throw new Error("Safe-zone modification was allowed");
const squareBuildPolicy = { ...policy, blockProtectionRadius: 15 };
if (canModifyBlock({ x: 20, z: 20 }, { x: 15, z: 15 }, squareBuildPolicy) ||
    !canModifyBlock({ x: 20, z: 20 }, { x: 16, z: 15 }, squareBuildPolicy))
  throw new Error("Build protection must be a square with the radius as its half-side");
const squareClaimPolicy = { ...squareBuildPolicy, claimExclusionRadius: 0 };
if (canPlaceClaim({ x: 20, y: 20, z: 20 }, 5, squareClaimPolicy) ||
    !canPlaceClaim({ x: 21, y: 20, z: 20 }, 5, squareClaimPolicy))
  throw new Error("Claim overlap must respect the square build protection corner");
if (!canModifyBlock({ x: 20, z: 0 }, { x: 20, z: 0 }, policy) || isWithinWorldBorder({ x: 101, z: 0 }, policy)) throw new Error("Border policy failed");
const buildAtSpawnPolicy = { ...policy, blockProtectionRadius: 0 };
if (!canModifyBlock({ x: 0, z: 0 }, { x: 0, z: 0 }, buildAtSpawnPolicy))
  throw new Error("Zero-radius block protection was not disabled");
if (canDamage({ x: 0, z: 0 }, { x: 20, z: 0 }, buildAtSpawnPolicy))
  throw new Error("Disabling block protection also disabled safe-zone PvP protection");
const releasePolicy = { spawnX: 800, spawnY: 100, spawnZ: 800, safeRadius: 24, borderRadius: 784, minimumX: 16, maximumX: 1584, minimumZ: 16, maximumZ: 1584, minimumY: 0, maximumY: 127 };
if (!isWithinWorldBorder({ x: 16, y: 100, z: 16 }, releasePolicy) ||
    !isWithinWorldBorder({ x: 1583, y: 127, z: 1583 }, releasePolicy) ||
    isWithinWorldBorder({ x: 1584, y: 100, z: 800 }, releasePolicy) ||
    isWithinWorldBorder({ x: 800, y: 128, z: 800 }, releasePolicy)) throw new Error("Release world bounds do not match the Unity world");
if (!canPlaceClaim({ x: 100, y: 60, z: 100 }, 10, releasePolicy) ||
    canPlaceClaim({ x: 20, y: 60, z: 100 }, 10, releasePolicy) ||
    canPlaceClaim({ x: 826, y: 60, z: 800 }, 10, releasePolicy) ||
    canPlaceClaim({ x: 100, y: 9, z: 100 }, 10, releasePolicy) ||
    canPlaceClaim({ x: 100, y: 118, z: 100 }, 10, releasePolicy))
  throw new Error("Claim placement must fit the world and avoid claim exclusion");
if (!canPlaceClaim({ x: 970, y: 7, z: 800 }, 7, releasePolicy) ||
    !canPlaceClaim({ x: 970, y: 120, z: 800 }, 7, releasePolicy) ||
    canPlaceClaim({ x: 970, y: 6, z: 800 }, 7, releasePolicy) ||
    canPlaceClaim({ x: 970, y: 121, z: 800 }, 7, releasePolicy))
  throw new Error("A 15-block Region Core cube must fit vertically inside the playable world");
const fixedCenter = { x: worldPolicy.spawnX, z: worldPolicy.spawnZ };
const originalPlayerSpawn = { ...playerSpawn };
try {
  setPlayerSpawn({ x: fixedCenter.x + 200, y: 70, z: fixedCenter.z + 200 });
  if (worldPolicy.spawnX !== fixedCenter.x || worldPolicy.spawnZ !== fixedCenter.z ||
      !isInSafeZone(fixedCenter) ||
      isInSafeZone({ x: playerSpawn.x, z: playerSpawn.z }))
    throw new Error("Moving player spawn shifted the fixed server safe zone");
} finally {
  setPlayerSpawn(originalPlayerSpawn);
}
console.log("Spawn safe-zone and world-border policy: OK");
