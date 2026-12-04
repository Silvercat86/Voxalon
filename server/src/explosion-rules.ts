import { BlockContentDefinition } from "./content-registry";
import { BlockPositionData } from "./protocol";
import { ExplosionProfile } from "./dynamite-profile";

export interface BlastPoint { x: number; y: number; z: number; }
export interface ExplosionImpact { damage: number; knockbackX: number; knockbackY: number; knockbackZ: number; }
export interface ExplosionWorld {
  voxelAt(position: BlockPositionData): number | undefined;
  blockById(id: number): BlockContentDefinition | undefined;
  isActiveClaimCore(position: BlockPositionData): boolean;
}

function sameCell(left: BlockPositionData, right: BlockPositionData): boolean {
  return left.x === right.x && left.y === right.y && left.z === right.z;
}

function solidAt(world: ExplosionWorld, position: BlockPositionData): boolean {
  const id = (world.voxelAt(position) ?? 0) & 0xff;
  if (id <= 1) return id === 1;
  const category = world.blockById(id)?.category;
  return category !== "Transparent" && category !== "Plant" && category !== "Water" && category !== "Lava";
}

/** Samples the unchanged pre-blast world; a destroyed outer block still shields blocks behind it this blast. */
export function hasDirectBlastLine(world: ExplosionWorld, from: BlastPoint, target: BlockPositionData): boolean {
  const to = { x: target.x + .5, y: target.y + .5, z: target.z + .5 };
  const dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
  const steps = Math.max(1, Math.ceil(Math.hypot(dx, dy, dz) * 12));
  const origin = { x: Math.floor(from.x), y: Math.floor(from.y), z: Math.floor(from.z) };
  for (let step = 1; step < steps; step++) {
    const t = step / steps;
    const position = { x: Math.floor(from.x + dx * t), y: Math.floor(from.y + dy * t), z: Math.floor(from.z + dz * t) };
    if (sameCell(position, origin) || sameCell(position, target)) continue;
    if (solidAt(world, position)) return false;
  }
  return true;
}

export function isRegionCoreHit(world: ExplosionWorld, from: BlastPoint, core: BlockPositionData, radius = 2.5): boolean {
  const center = { x: core.x + .5, y: core.y + .5, z: core.z + .5 };
  return Number.isFinite(radius) && radius > 0 &&
    Math.hypot(center.x - from.x, center.y - from.y, center.z - from.z) <= radius &&
    hasDirectBlastLine(world, from, core);
}

export function calculateExplosion(world: ExplosionWorld, center: BlastPoint,
    profile: ExplosionProfile = { power: 4 }): BlockPositionData[] {
  const destroyed = new Map<string, BlockPositionData>();
  const sampled = new Map<string, { id: number; resistance: number }>();
  const { power, resistanceCap } = profile;
  if (![center.x, center.y, center.z, power].every(Number.isFinite) || power <= 0 || power > 16 ||
      (resistanceCap !== undefined && (!Number.isFinite(resistanceCap) || resistanceCap < 0))) return [];
  // Minecraft's boundary rays: 16^3 directions, 0.3-block steps and 0.225 energy loss per step.
  for (let ix = 0; ix < 16; ix++) for (let iy = 0; iy < 16; iy++) for (let iz = 0; iz < 16; iz++) {
    if (ix !== 0 && ix !== 15 && iy !== 0 && iy !== 15 && iz !== 0 && iz !== 15) continue;
    let dx = ix / 15 * 2 - 1, dy = iy / 15 * 2 - 1, dz = iz / 15 * 2 - 1;
    const length = Math.hypot(dx, dy, dz);
    dx /= length; dy /= length; dz /= length;
    let hash = ((Math.floor(center.x) * 73856093) ^ (Math.floor(center.y) * 19349663) ^
      (Math.floor(center.z) * 83492791) ^ (ix * 374761393) ^ (iy * 668265263) ^ (iz * 2147483647)) | 0;
    hash ^= hash >>> 13;
    hash = Math.imul(hash, 1274126177);
    hash ^= hash >>> 16;
    let energy = power * (0.7 + (hash >>> 0) / 4294967296 * 0.6);
    let x = center.x, y = center.y, z = center.z;
    for (let step = 0; energy > 0 && step < 96; step++) {
      const position = { x: Math.floor(x), y: Math.floor(y), z: Math.floor(z) };
      const key = `${position.x},${position.y},${position.z}`;
      let sample = sampled.get(key);
      if (sample === undefined) {
        const id = (world.voxelAt(position) ?? 0) & 0xff;
        const block = id > 1 ? world.blockById(id) : undefined;
        sample = { id, resistance: block?.blastResistance ?? (block?.category === "Solid" ? 3 : 0.5) };
        sampled.set(key, sample);
      }
      const { id } = sample;
      if (id === 1) break;
      if (id > 1) {
        energy -= (Math.min(sample.resistance, resistanceCap ?? Infinity) + 0.3) * 0.3;
        if (energy > 0 && !world.isActiveClaimCore(position))
          destroyed.set(key, position);
      }
      x += dx * 0.3; y += dy * 0.3; z += dz * 0.3;
      energy -= 0.225;
    }
  }
  return [...destroyed.values()];
}

export function calculateExplosionImpact(center: BlastPoint, target: BlastPoint, unobstructed: boolean,
    radius = 6, maximumDamage = 14): ExplosionImpact | undefined {
  if (!unobstructed || ![center.x, center.y, center.z, target.x, target.y, target.z, radius, maximumDamage]
      .every(Number.isFinite) || radius <= 0 || maximumDamage <= 0) return undefined;
  const dx = target.x - center.x, dy = target.y - center.y, dz = target.z - center.z;
  const distance = Math.hypot(dx, dy, dz);
  if (distance > radius) return undefined;
  const exposure = 1 - distance / radius;
  const damage = Math.max(1, Math.round(maximumDamage * exposure));
  const length = Math.max(.01, distance);
  const impulse = 8 * exposure;
  return { damage, knockbackX: dx / length * impulse, knockbackY: Math.max(1, dy / length * impulse + 2),
    knockbackZ: dz / length * impulse };
}
