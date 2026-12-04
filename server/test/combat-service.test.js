const { performMeleeAttack } = require("../dist/application/combat-service");
const { itemsById } = require("../dist/content-registry");
const { enchantmentComponents } = require("../dist/enchantments");

function transform(x, z) {
  return { clientTick: 1, x, y: 20, z, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 };
}
function player(id, x, z) {
  return {
    entityId: id, joined: true, health: 20, lifeState: "alive", lastAcceptedTransform: transform(x, z), lastAttackAt: 0,
    inventory: { selected: () => ({ itemId: 99, count: 1 }) }, equipment: [],
  };
}
const dependencies = {
  getAttackDamage: itemId => itemId === 99 ? 7 : undefined,
  getArmor: () => 0,
  canDamage: () => true,
  isSolid: () => false,
};
const attacker = player(1, 0, 0);
const target = player(2, 3, 0);
let result = performMeleeAttack(attacker, target, 500, dependencies);
if (result.kind !== "applied" || result.damage !== 7 || target.health !== 13 || attacker.lastAttackAt !== 500)
  throw new Error("Applied attack must mutate only authoritative combat state");
result = performMeleeAttack(attacker, target, 699, dependencies);
if (result.kind !== "rejected" || result.code !== "rate_limited") throw new Error("Cooldown must be an explicit rejection");
result = performMeleeAttack(attacker, player(3, 5, 0), 1000, dependencies);
if (result.kind !== "rejected" || result.code !== "out_of_range") throw new Error("Reach validation belongs to combat service");
const armored = player(4, 3, 0);
armored.equipment = [609, 610, 611, 612].map(itemId => ({ itemId, count: 1 }));
attacker.inventory.selected = () => ({ itemId: 503, count: 1 });
const contentDependencies = { ...dependencies,
  getAttackDamage: itemId => itemsById.get(itemId)?.attackDamage,
  getArmor: itemId => itemsById.get(itemId)?.armor,
};
result = performMeleeAttack(attacker, armored, 1200, contentDependencies);
if (result.kind !== "applied" || result.damage !== 3)
  throw new Error(`Iron equipment was not applied through content combat stats: ${result.damage}`);
const enchantedAttacker = player(5, 0, 0);
enchantedAttacker.inventory.selected = () => ({ itemId: 99, count: 1,
  components: enchantmentComponents("minecraft:sharpness", 5) });
const enchantedTarget = player(6, 3, 0);
enchantedTarget.equipment = [609, 610, 611, 612].map(itemId => ({ itemId, count: 1,
  components: enchantmentComponents("minecraft:protection", 4) }));
result = performMeleeAttack(enchantedAttacker, enchantedTarget, 500, dependencies);
if (result.kind !== "applied" || result.damage !== 4 || enchantedTarget.health !== 16)
  throw new Error(`Sharpness V (+3) and full Protection IV (64%) must apply in order: ${result.damage}`);
console.log("Combat application service: OK");
