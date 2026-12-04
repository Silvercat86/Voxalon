/** Fixed 20 Hz, quantized voxel motion shared with the Unity client. */
export const DROP_STEP_SECONDS = .05;
const radius = .125;
const maximumSubstep = .2;
const quantum = 4096;

export interface DropMotion {
  x: number; y: number; z: number;
  vx: number; vy: number; vz: number;
  resting: boolean;
}

export type SolidVoxel = (x: number, y: number, z: number) => boolean;

function quantize(value: number): number { return Math.floor(value * quantum + .5) / quantum; }

function collides(x: number, y: number, z: number, solid: SolidVoxel): boolean {
  // The two corners of an axis often land in the same voxel. Check each
  // distinct voxel once and avoid allocating three arrays per substep.
  const minX = Math.floor(x - radius), maxX = Math.floor(x + radius);
  const minY = Math.floor(y - radius), maxY = Math.floor(y + radius);
  const minZ = Math.floor(z - radius), maxZ = Math.floor(z + radius);
  for (let voxelX = minX; voxelX <= maxX; voxelX++)
  for (let voxelY = minY; voxelY <= maxY; voxelY++)
  for (let voxelZ = minZ; voxelZ <= maxZ; voxelZ++)
    if (solid(voxelX, voxelY, voxelZ)) return true;
  return false;
}

function moveAxis(motion: DropMotion, axis: "x" | "y" | "z", distance: number, solid: SolidVoxel): boolean {
  if (distance === 0) return false;
  const steps = Math.max(1, Math.ceil(Math.abs(distance) / maximumSubstep));
  const increment = distance / steps;
  for (let index = 0; index < steps; index++) {
    const candidate = motion[axis] + increment;
    const x = axis === "x" ? candidate : motion.x;
    const y = axis === "y" ? candidate : motion.y;
    const z = axis === "z" ? candidate : motion.z;
    if (collides(x, y, z, solid)) return true;
    motion[axis] = candidate;
  }
  return false;
}

export function stepDropMotion(current: DropMotion, solid: SolidVoxel): DropMotion {
  if (current.resting) return current;
  const next = { ...current };
  // Minecraft item entities apply 0.04 block/tick gravity before moving,
  // then retain 98% of vertical velocity in air.
  next.vy = quantize(next.vy - .04);
  const hitY = moveAxis(next, "y", next.vy, solid);
  next.vy = hitY ? 0 : quantize(next.vy * .98);
  if (moveAxis(next, "x", next.vx, solid)) next.vx = 0;
  if (moveAxis(next, "z", next.vz, solid)) next.vz = 0;
  const friction = hitY && current.vy <= 0 ? .6 * .98 : .98;
  next.vx = Math.abs(next.vx) < .005 ? 0 : quantize(next.vx * friction);
  next.vz = Math.abs(next.vz) < .005 ? 0 : quantize(next.vz * friction);
  next.x = quantize(next.x); next.y = quantize(next.y); next.z = quantize(next.z);
  next.resting = hitY && next.vx === 0 && next.vz === 0;
  return next;
}
