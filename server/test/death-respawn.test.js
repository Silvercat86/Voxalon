const assert = require("node:assert/strict");
const { PlayerInventory } = require("../dist/player-inventory");
const { applyDeath } = require("../dist/death-service");
const { deathDropPolicy } = require("../dist/death-drop-policy");
const { meteorScrapComponents, isMeteorScrap, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");
const { applyRespawnIfEligible } = require("../dist/respawn-service");

const inventory = new PlayerInventory();
inventory.grant([
  { itemId: 2, count: 4, slot: 0 },
  { itemId: 3, count: 5, slot: 1 },
  { itemId: 4, count: 6, slot: 2 },
  { itemId: 8, count: 64, slot: 3 },
  { itemId: 9, count: 32, slot: 6 },
]);
const state = {
  inventory,
  equipment: [{ itemId: 605, count: 1 }, { itemId: 606, count: 1 }, { itemId: 0, count: 0 }, { itemId: 0, count: 0 }],
  equipmentRevision: 0,
  health: 1,
  lifeState: "alive",
  openContainers: new Map([[1, {}]]),
};
const policy = { inventorySlotDropChance: 0.5, armorPieceDropChance: 0.25 };
const rolls = [0.1, 0.9, 0.2, 0.9];
const death = applyDeath(state, 1000, 3000, policy, () => rolls.shift() ?? 1);
if (death === undefined || death.drops.length !== 2 || death.inventoryChanges.length !== 1 ||
    inventory.slot(0).itemId !== 2 || inventory.slot(1).itemId !== 3 || inventory.slot(2).itemId !== 4 ||
    inventory.slot(3).itemId !== 0 || inventory.slot(6).itemId !== 9 ||
    state.equipment[0].itemId !== 0 || state.equipment[1].itemId !== 606 || state.lifeState !== "dead")
  throw new Error("Death drop policy did not protect the first three hotbar slots and retain non-dropped items");
if (applyDeath(state, 1001, 3000) !== undefined) throw new Error("Repeated death was not idempotent");
if (applyRespawnIfEligible(state, 3999)) throw new Error("Early respawn was accepted");
if (!applyRespawnIfEligible(state, 4000) || state.lifeState !== "alive" || state.health !== 20)
  throw new Error("Eligible respawn failed");
console.log("Partial death drops, protected hotbar, idempotence and respawn eligibility: OK");

const protectedInventory = new PlayerInventory();
protectedInventory.grant([{ itemId: 1102, count: 1, slot: 4 },
  { itemId: NETHERITE_SCRAP_ITEM_ID, count: 1, components: meteorScrapComponents(), slot: 0 },
  { itemId: 8, count: 16, slot: 5 }]);
const protectedState = { inventory: protectedInventory,
  equipment: [{ itemId: 610, count: 1 }, { itemId: 0, count: 0 }, { itemId: 0, count: 0 }, { itemId: 0, count: 0 }],
  equipmentRevision: 0, health: 20, lifeState: "alive", coins: 500, openContainers: new Map() };
const protectedDeath = applyDeath(protectedState, 10_000, 3000, deathDropPolicy, () => 0);
assert.equal(protectedDeath.drops.some(drop => drop.itemId === 1102), false, "Pickaxe remains protected in any inventory slot");
assert.equal(protectedDeath.drops.some(drop => drop.itemId === 610), false, "Equipped armor is protected");
assert.equal(protectedDeath.drops.some(drop => isMeteorScrap(drop.itemId, drop.components)), true,
  "Meteor scrap trophy always drops, even in the hotbar");
assert.equal(protectedState.coins, 500, "Death does not alter the wallet");
