import { isWithinWorldBorder, WorldPolicy } from "./anarchy-policy";

export interface SpawnVoxelReader {
  getResolvedVoxel(position: { x: number; y: number; z: number }): number | undefined;
}

export interface ValidatedSpawn {
  surfaceY: number;
  dropDistance: number;
}

export interface ResolvedSpawn extends ValidatedSpawn {
  x: number;
  y: number;
  z: number;
}

function isAir(voxel: number | undefined): boolean { return voxel === undefined || (voxel & 0xff) === 0; }

/**
 * Checks the server's actual spawn, rather than trusting package metadata.
 * A spawn may be above terrain to allow a short safe fall, but cannot be in a
 * block, outside the world, or floating beyond the configured drop distance.
 */
export function validateSpawn(
  world: SpawnVoxelReader,
  policy: WorldPolicy,
  maximumDrop = Math.max(0, Math.min(127, Number.parseInt(process.env.SPAWN_MAX_DROP ?? "64", 10) || 64)),
): ValidatedSpawn {
  const x = Math.floor(policy.spawnX), y = Math.floor(policy.spawnY), z = Math.floor(policy.spawnZ);
  if (![policy.spawnX, policy.spawnY, policy.spawnZ].every(Number.isInteger))
    throw new Error("Spawn coordinates must be integers");
  if (!isWithinWorldBorder({ x, y, z }, policy)) throw new Error("Spawn is outside the configured world border");
  if (y < 1 || y + 1 > (policy.maximumY ?? 127)) throw new Error("Spawn does not leave room for the player body");
  if (!isAir(world.getResolvedVoxel({ x, y, z })) || !isAir(world.getResolvedVoxel({ x, y: y + 1, z })))
    throw new Error("Spawn intersects terrain");

  const minimumY = Math.max(0, y - maximumDrop);
  for (let surfaceY = y - 1; surfaceY >= minimumY; surfaceY--) {
    if (!isAir(world.getResolvedVoxel({ x, y: surfaceY, z })))
      return { surfaceY, dropDistance: y - surfaceY - 1 };
  }
  throw new Error(`Spawn has no terrain within ${maximumDrop} blocks below it`);
}

/** Chooses a safe surface spawn in a disk around the configured centre. */
export function resolveRandomSurfaceSpawn(
  world: SpawnVoxelReader,
  policy: WorldPolicy,
  isSafeSurface: (blockId: number) => boolean,
  random: () => number = Math.random,
  radius = Number.parseInt(process.env.SPAWN_RANDOM_RADIUS ?? "128", 10),
  attempts = Number.parseInt(process.env.SPAWN_RANDOM_ATTEMPTS ?? "128", 10),
): ResolvedSpawn {
  radius = Number.isFinite(radius) ? Math.max(0, radius) : 128;
  attempts = Number.isFinite(attempts) ? Math.max(1, attempts) : 128;
  const centerX = Math.floor(policy.spawnX), centerZ = Math.floor(policy.spawnZ);
  const minimumY = policy.minimumY ?? 0, maximumY = policy.maximumY ?? 127;
  for (let attempt = 0; attempt < attempts; attempt++) {
    const angle = random() * Math.PI * 2;
    const distance = Math.sqrt(random()) * radius;
    const x = Math.round(centerX + Math.cos(angle) * distance);
    const z = Math.round(centerZ + Math.sin(angle) * distance);
    if (!isWithinWorldBorder({ x, z }, policy)) continue;
    for (let surfaceY = maximumY - 2; surfaceY >= minimumY; surfaceY--) {
      const surface = world.getResolvedVoxel({ x, y: surfaceY, z });
      const blockId = surface === undefined ? 0 : surface & 0xff;
      if (!isSafeSurface(blockId)) continue;
      const y = surfaceY + 1;
      if (!isAir(world.getResolvedVoxel({ x, y, z })) || !isAir(world.getResolvedVoxel({ x, y: y + 1, z }))) continue;
      return { x, y, z, surfaceY, dropDistance: 0 };
    }
  }
  throw new Error(`No safe surface spawn found within ${radius} blocks after ${attempts} attempts`);
}

/** Validates the configured arrival point without changing any coordinate. */
export function validateExactSpawn(
  world: SpawnVoxelReader,
  policy: WorldPolicy,
  isSafeSurface: (blockId: number) => boolean,
): void {
  const x = policy.spawnX, y = policy.spawnY, z = policy.spawnZ;
  if (![x, z].every(Number.isFinite) || !Number.isInteger(y) || !isWithinWorldBorder({ x, y, z }, policy) ||
      y < (policy.minimumY ?? 0) + 1 || y + 1 > (policy.maximumY ?? 127))
    throw new Error("Exact spawn must have finite X/Z and integer Y with room for the player inside the world border");
  const blockX = Math.floor(x), blockZ = Math.floor(z);
  if (!isSafeSurface((world.getResolvedVoxel({ x: blockX, y: y - 1, z: blockZ }) ?? 0) & 0xff) ||
      !isAir(world.getResolvedVoxel({ x: blockX, y, z: blockZ })) ||
      !isAir(world.getResolvedVoxel({ x: blockX, y: y + 1, z: blockZ })))
    throw new Error(`Exact spawn ${x},${y},${z} has no safe floor or intersects terrain`);
}

/** Finds clear ground in an annulus around the player's actual spawn point. */
export function resolveRandomSurfaceDestination(
  world: SpawnVoxelReader,
  policy: WorldPolicy,
  isSafeSurface: (blockId: number) => boolean,
  center: { x: number; z: number },
  minRadius: number,
  maxRadius: number,
  random: () => number = Math.random,
  attempts = 256,
  isAllowed: (position: { x: number; y: number; z: number }) => boolean = () => true,
): ResolvedSpawn {
  if (![center.x, center.z, minRadius, maxRadius].every(Number.isFinite) ||
      minRadius < 0 || maxRadius <= minRadius)
    throw new Error("Invalid random teleport radius or center");
  const minimumY = policy.minimumY ?? 0, maximumY = policy.maximumY ?? 127;
  for (let attempt = 0; attempt < attempts; attempt++) {
    const angle = random() * Math.PI * 2;
    const distance = Math.sqrt(minRadius ** 2 + random() * (maxRadius ** 2 - minRadius ** 2));
    const x = Math.floor(center.x + Math.cos(angle) * distance);
    const z = Math.floor(center.z + Math.sin(angle) * distance);
    const arrivalX = x + 0.5, arrivalZ = z + 0.5;
    const actualDistance = Math.hypot(arrivalX - center.x, arrivalZ - center.z);
    if (actualDistance < minRadius || actualDistance > maxRadius ||
        !isWithinWorldBorder({ x: arrivalX, z: arrivalZ }, policy)) continue;
    for (let surfaceY = maximumY - 3; surfaceY >= minimumY; surfaceY--) {
      const voxel = world.getResolvedVoxel({ x, y: surfaceY, z });
      if (!isSafeSurface((voxel ?? 0) & 0xff)) continue;
      const y = surfaceY + 1;
      if (!isAir(world.getResolvedVoxel({ x, y, z })) ||
          !isAir(world.getResolvedVoxel({ x, y: y + 1, z }))) continue;
      if (!isAllowed({ x, y, z })) continue;
      return { x: arrivalX, y: y + 0.1, z: arrivalZ, surfaceY, dropDistance: 0.1 };
    }
  }
  throw new Error(`No safe random teleport destination at radius ${minRadius}-${maxRadius} after ${attempts} attempts`);
}
