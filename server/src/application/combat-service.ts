import { InventorySlotData } from "../player-inventory";
import { PlayerLifeState } from "../player-state-store";
import { PlayerTransformData } from "../protocol";
import { calculateMeleeDamage, canAttackAt, hasVoxelLineOfSight, isTargetInMeleeReach } from "../combat-rules";
import { enchantmentLevel, sharpnessBonus } from "../enchantments";

/** Minimal state the combat operation needs.  It deliberately has no WebSocket dependency. */
export interface CombatantRuntime {
  entityId: number;
  joined: boolean;
  health: number;
  lifeState: PlayerLifeState;
  lastAcceptedTransform?: PlayerTransformData;
  lastAttackAt: number;
  inventory: { selected(): InventorySlotData };
  equipment: InventorySlotData[];
}

export type CombatResult<TCombatant extends CombatantRuntime = CombatantRuntime> =
  | { kind: "rejected"; code: "invalid_state" | "rate_limited" | "out_of_range"; message: string }
  | { kind: "applied"; target: TCombatant; damage: number; knockbackX: number; knockbackY: number; knockbackZ: number; killed: boolean };

export interface MeleeAttackDependencies {
  getAttackDamage(itemId: number): number | undefined;
  getArmor(itemId: number): number | undefined;
  canDamage(attacker: PlayerTransformData, target: PlayerTransformData): boolean;
  isSolid(x: number, y: number, z: number): boolean;
}

export function performMeleeAttack<TCombatant extends CombatantRuntime>(
  attacker: TCombatant,
  target: TCombatant | undefined,
  now: number,
  dependencies: MeleeAttackDependencies,
): CombatResult<TCombatant> {
  const attackerTransform = attacker.lastAcceptedTransform;
  const targetTransform = target?.lastAcceptedTransform;
  if (!attacker.joined || attackerTransform === undefined || attacker.lifeState !== "alive" ||
      target === undefined || target === attacker || !target.joined || target.lifeState !== "alive" ||
      targetTransform === undefined) {
    return { kind: "rejected", code: "invalid_state", message: "Rejected attack" };
  }
  if (!canAttackAt(attacker.lastAttackAt, now, 200))
    return { kind: "rejected", code: "rate_limited", message: "Attack cooldown has not elapsed" };
  if (!isTargetInMeleeReach(attackerTransform, targetTransform, 4))
    return { kind: "rejected", code: "out_of_range", message: "Target is out of reach" };
  if (!dependencies.canDamage(attackerTransform, targetTransform))
    return { kind: "rejected", code: "invalid_state", message: "PvP is disabled in the spawn safe zone" };

  const eye = { x: attackerTransform.x, y: attackerTransform.y + 1.6, z: attackerTransform.z };
  const targetBody = { x: targetTransform.x, y: targetTransform.y + 1, z: targetTransform.z };
  if (!hasVoxelLineOfSight(eye, targetBody, dependencies.isSolid))
    return { kind: "rejected", code: "invalid_state", message: "Target is occluded" };

  attacker.lastAttackAt = now;
  const held = attacker.inventory.selected();
  const attackDamage = (dependencies.getAttackDamage(held.itemId) ?? 1) +
    (dependencies.getAttackDamage(held.itemId) !== undefined ?
      sharpnessBonus(enchantmentLevel(held.components, "minecraft:sharpness")) : 0);
  const armor = target.equipment.reduce((sum, slot) => sum + (dependencies.getArmor(slot.itemId) ?? 0), 0);
  const protection = target.equipment.reduce((sum, slot) => sum +
    (dependencies.getArmor(slot.itemId) !== undefined ? enchantmentLevel(slot.components, "minecraft:protection") : 0), 0);
  const damage = calculateMeleeDamage(attackDamage, armor, protection);
  target.health = Math.max(0, target.health - damage);
  const horizontalLength = Math.max(.001, Math.sqrt(
    (targetTransform.x - attackerTransform.x) ** 2 + (targetTransform.z - attackerTransform.z) ** 2,
  ));
  return {
    kind: "applied", target, damage,
    knockbackX: (targetTransform.x - attackerTransform.x) / horizontalLength * 6,
    knockbackY: 2,
    knockbackZ: (targetTransform.z - attackerTransform.z) / horizontalLength * 6,
    killed: target.health === 0,
  };
}
