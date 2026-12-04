import { protectionMultiplier } from "./enchantments";

export interface CombatPoint { x: number; y: number; z: number }

export function canAttackAt(lastAttackAt: number, now: number, cooldownMs: number): boolean {
  return now - lastAttackAt >= cooldownMs;
}

export function calculateMeleeDamage(attackDamage: number, armor: number, protectionLevels = 0): number {
  const afterArmor = Math.max(1, attackDamage - Math.floor(Math.max(0, armor) / 5));
  return Math.max(1, Math.round(afterArmor * protectionMultiplier(protectionLevels)));
}

export function isTargetInMeleeReach(attacker: CombatPoint, target: CombatPoint, reach: number): boolean {
  const dx = target.x - attacker.x, dy = target.y - attacker.y, dz = target.z - attacker.z;
  return dx * dx + dy * dy + dz * dz <= reach * reach;
}

export function hasVoxelLineOfSight(from: CombatPoint, to: CombatPoint, isSolid: (x: number, y: number, z: number) => boolean): boolean {
  const dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
  const steps = Math.max(1, Math.ceil(Math.sqrt(dx * dx + dy * dy + dz * dz) * 4));
  for (let i = 1; i < steps; i++) {
    const t = i / steps;
    if (isSolid(Math.floor(from.x + dx * t), Math.floor(from.y + dy * t), Math.floor(from.z + dz * t))) return false;
  }
  return true;
}
