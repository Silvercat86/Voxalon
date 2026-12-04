export interface WorldPolicy {
  // Legacy field names: X/Z are the fixed centre of server zones, never the random player arrival point.
  spawnX: number; spawnY: number; spawnZ: number; safeRadius: number; borderRadius: number;
  blockProtectionRadius?: number;
  claimExclusionRadius?: number;
  spawnTraderRadius?: number;
  minimumX?: number; maximumX?: number; minimumZ?: number; maximumZ?: number;
  minimumY?: number; maximumY?: number;
}
const configuredSafeRadius = Math.max(0, Number(process.env.SPAWN_PVP_SAFE_RADIUS ?? process.env.SPAWN_SAFE_RADIUS ?? 50));
const minimumX = Number(process.env.WORLD_MIN_X ?? 16);
const maximumX = Number(process.env.WORLD_MAX_X ?? 1584);
const minimumZ = Number(process.env.WORLD_MIN_Z ?? 16);
const maximumZ = Number(process.env.WORLD_MAX_Z ?? 1584);
export const worldPolicy: WorldPolicy = {
  spawnX: (minimumX + maximumX) / 2, spawnY: Number(process.env.SPAWN_Y ?? 100), spawnZ: (minimumZ + maximumZ) / 2,
  // The Unity world renders chunks 1..98 of a 100x100, 16-block grid. Keep
  // authoritative positions inside that same playable square.
  safeRadius: configuredSafeRadius,
  blockProtectionRadius: Math.max(0, Number(process.env.SPAWN_BUILD_PROTECTION_RADIUS ?? process.env.SPAWN_BLOCK_PROTECTION_RADIUS ?? 75)),
  claimExclusionRadius: Math.max(0, Number(process.env.CLAIM_EXCLUSION_RADIUS ?? 160)),
  spawnTraderRadius: Math.max(1, Number(process.env.SPAWN_TRADER_RADIUS ?? 24)),
  borderRadius: Math.max(64, Number(process.env.WORLD_BORDER_RADIUS ?? 784)),
  minimumX, maximumX,
  minimumZ, maximumZ,
  minimumY: Number(process.env.WORLD_MIN_Y ?? 0), maximumY: Number(process.env.WORLD_MAX_Y ?? 127),
};
export function isWithinWorldBorder(point: { x: number; y?: number; z: number }, policy = worldPolicy): boolean {
  const hasExplicitBounds = policy.minimumX !== undefined && policy.maximumX !== undefined &&
    policy.minimumZ !== undefined && policy.maximumZ !== undefined;
  const horizontal = Number.isFinite(point.x) && Number.isFinite(point.z) && (hasExplicitBounds
    ? point.x >= policy.minimumX! && point.x < policy.maximumX! && point.z >= policy.minimumZ! && point.z < policy.maximumZ!
    : Math.abs(point.x - policy.spawnX) <= policy.borderRadius && Math.abs(point.z - policy.spawnZ) <= policy.borderRadius);
  if (!horizontal || point.y === undefined) return horizontal;
  return Number.isFinite(point.y) && point.y >= (policy.minimumY ?? -64) && point.y <= (policy.maximumY ?? 320);
}
export function isInSafeZone(point: { x: number; z: number }, policy = worldPolicy): boolean {
  return isWithinSquareZone(point, policy.safeRadius, policy);
}
export function isBlockProtectedAtSpawn(point: { x: number; z: number }, policy = worldPolicy): boolean {
  const radius = policy.blockProtectionRadius ?? policy.safeRadius;
  return radius > 0 && isWithinSquareZone(point, radius, policy);
}
function isWithinSquareZone(point: { x: number; z: number }, radius: number, policy: WorldPolicy): boolean {
  return Math.abs(point.x - policy.spawnX) <= radius && Math.abs(point.z - policy.spawnZ) <= radius;
}
export function isInSpawnTraderZone(point: { x: number; z: number }, radius = worldPolicy.spawnTraderRadius ?? 24, policy = worldPolicy): boolean {
  return (point.x - policy.spawnX) ** 2 + (point.z - policy.spawnZ) ** 2 <= radius ** 2;
}
export function canDamage(attacker: { x: number; z: number }, target: { x: number; z: number }, policy = worldPolicy): boolean {
  return !isInSafeZone(attacker, policy) && !isInSafeZone(target, policy);
}
export function canModifyBlock(player: { x: number; z: number }, block: { x: number; z: number }, policy = worldPolicy): boolean {
  return isWithinWorldBorder(player, policy) && isWithinWorldBorder(block, policy) && !isBlockProtectedAtSpawn(block, policy);
}

/** Reject a claim if any part leaves the world or covers protected spawn blocks. */
export function canPlaceClaim(center: { x: number; y: number; z: number }, radius: number, policy = worldPolicy): boolean {
  if (![center.x, center.y, center.z, radius].every(Number.isSafeInteger) || radius < 0) return false;
  const exclusion = policy.claimExclusionRadius ?? 160;
  if ((center.x - policy.spawnX) ** 2 + (center.z - policy.spawnZ) ** 2 <= exclusion ** 2) return false;
  const minimum = { x: center.x - radius, y: center.y - radius, z: center.z - radius };
  const maximum = { x: center.x + radius, y: center.y + radius, z: center.z + radius };
  if (!isWithinWorldBorder(minimum, policy) || !isWithinWorldBorder(maximum, policy)) return false;
  const closestX = Math.max(minimum.x, Math.min(policy.spawnX, maximum.x));
  const closestZ = Math.max(minimum.z, Math.min(policy.spawnZ, maximum.z));
  return !isBlockProtectedAtSpawn({ x: closestX, z: closestZ }, policy);
}
