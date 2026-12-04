const assert = require("node:assert/strict");
const { PlayerInventory } = require("../dist/player-inventory");
const { createContainerSlotChangedPacket, createEntityEquipmentPacket, readContainerMove, readDropSelectedItem } = require("../dist/protocol");
const { canonicalTag, hasEnchantmentGlint, itemComponentsEqual, validateItemComponents } = require("../dist/item-tags");
const { encodeItemComponents, decodeItemComponents } = require("../dist/item-tag-codec");
const { blocksById, contentDocument, itemsById, lootTablesByBlockId, maximumStackForItem, recipesByKey } = require("../dist/content-registry");

assert.equal(contentDocument.minecraftVersion, "1.16.5");
assert.equal(blocksById.size, 57);
assert.equal(itemsById.size, 50);
assert.equal(blocksById.get(50).key, "game:dynamite");
assert.equal(recipesByKey.get("game:dynamite").result.itemId, 50);
assert.equal(recipesByKey.has("minecraft:gold_block"), false);
assert.equal(recipesByKey.has("minecraft:diamond_block"), false);
assert.equal(lootTablesByBlockId.size, 54);
assert.equal(maximumStackForItem(2), 64);
assert.equal(maximumStackForItem(1101), 1);
const dropOnePacket = Buffer.alloc(9); dropOnePacket[8] = 0;
const dropAllPacket = Buffer.alloc(9); dropAllPacket[8] = 1;
assert.equal(readDropSelectedItem(dropOnePacket), false);
assert.equal(readDropSelectedItem(dropAllPacket), true);
dropAllPacket[8] = 2;
assert.equal(readDropSelectedItem(dropAllPacket), null);

const inventory = new PlayerInventory();
assert.equal(inventory.snapshot().slots.length, 24, "Player inventory has six hotbar and eighteen main slots");
const legacyInventory = new PlayerInventory({ slots: Array.from({ length: 30 }, (_, index) =>
  index < 24 || index === 29 ? { itemId: 1101, count: 1 } : { itemId: 0, count: 0 }) });
assert.equal(legacyInventory.snapshot().slots.length, 24);
assert.deepEqual(legacyInventory.takeMigrationOverflow(), [{ itemId: 1101, count: 1 }],
  "Items from a full legacy inventory are preserved for in-world migration drops");
assert.deepEqual(new PlayerInventory({ slots: [{ itemId: 1806, count: 2 }] }).slot(0),
  { itemId: 50, count: 2 }, "Saved dynamite items should migrate to the block ID");
assert.deepEqual(inventory.selected(), { itemId: 0, count: 0 });
assert.equal(inventory.isEmpty(), true);

const added = inventory.add(4, 65);
assert.equal(added.length, 2);
assert.deepEqual(inventory.snapshot().slots.slice(0, 2), [
  { itemId: 4, count: 64 },
  { itemId: 4, count: 1 },
]);
assert.equal(inventory.Revision, 1);
assert.equal(inventory.isEmpty(), false);

assert.equal(inventory.selectHotbarSlot(1), true);
assert.deepEqual(inventory.consumeSelected(4), { slot: 1, itemId: 0, count: 0 });
assert.equal(inventory.Revision, 2);
assert.equal(inventory.selectHotbarSlot(6), false);

assert.deepEqual(inventory.move(0, 2, 10), [
  { slot: 0, itemId: 4, count: 54 },
  { slot: 2, itemId: 4, count: 10 },
]);
assert.equal(inventory.Revision, 3);

const restored = new PlayerInventory(inventory.snapshot());
assert.equal(restored.snapshot().selectedHotbarSlot, 1);
assert.deepEqual(restored.snapshot().slots, inventory.snapshot().slots);

const equipmentExchange = new PlayerInventory();
equipmentExchange.add(605, 1);
const equipped = equipmentExchange.swapExternal(0, { itemId: 0, count: 0 });
assert.deepEqual(equipped, {
  inventory: { slot: 0, itemId: 0, count: 0 },
  external: { itemId: 605, count: 1 },
});
const unequipped = equipmentExchange.swapExternal(0, equipped.external);
assert.deepEqual(unequipped, {
  inventory: { slot: 0, itemId: 605, count: 1 },
  external: { itemId: 0, count: 0 },
});

const externalMoves = new PlayerInventory();
externalMoves.grant([{ itemId: 5, count: 10, slot: 0 }]);
const partialExternal = externalMoves.moveExternal(0, { itemId: 0, count: 0 }, 4, true);
assert.deepEqual(externalMoves.slot(0), { itemId: 5, count: 6 });
assert.deepEqual(partialExternal.external, { itemId: 5, count: 4, components: undefined });
externalMoves.grant([{ itemId: 5, count: 60, slot: 1 }]);
const mergedExternal = externalMoves.moveExternal(1, { itemId: 5, count: 10 }, 0, false);
assert.deepEqual(externalMoves.slot(1), { itemId: 5, count: 64 });
assert.deepEqual(mergedExternal.external, { itemId: 5, count: 6 });

const developmentLoadout = new PlayerInventory();
assert.equal(developmentLoadout.ensureMinimum([{ itemId: 504, count: 1 }, { itemId: 605, count: 1 }]), true);
assert.equal(developmentLoadout.ensureMinimum([{ itemId: 504, count: 1 }, { itemId: 605, count: 1 }]), false);
assert.equal(developmentLoadout.snapshot().slots.filter(slot => slot.itemId === 504).length, 1);
assert.equal(developmentLoadout.snapshot().slots.filter(slot => slot.itemId === 605).length, 1);

const crafting = new PlayerInventory();
crafting.add(7, 4);
crafting.add(1801, 2);
const craftingRevision = crafting.Revision;
const crafted = crafting.craft([{ itemId: 7, count: 2 }, { itemId: 1801, count: 1 }], { itemId: 501, count: 1 }, 1);
assert.notEqual(crafted, null);
assert.equal(crafting.Revision, craftingRevision + 1);
assert.deepEqual(crafting.snapshot().slots.slice(0, 3).map(slot => [slot.itemId, slot.count]), [
  [7, 2], [1801, 1], [501, 1],
]);
const beforeRejectedCraft = crafting.snapshot();
assert.equal(crafting.craft([{ itemId: 8, count: 2 }], { itemId: 502, count: 1 }, 1), null);
assert.deepEqual(crafting.snapshot(), beforeRejectedCraft);

const delta = createContainerSlotChangedPacket(7, 12, 3, 4, 5);
assert.equal(delta.length, 27);
assert.equal(delta[8], 1);
assert.equal(delta.readUInt32LE(13), 12);
assert.equal(delta.readUInt16LE(17), 3);
assert.equal(delta.readUInt16LE(19), 4);
assert.equal(delta.readUInt16LE(21), 5);
assert.equal(delta.readUInt32LE(23), 0);

const equipmentPacket = createEntityEquipmentPacket(9, 42, [
  { itemId: 605 }, { itemId: 606 }, { itemId: 607 }, { itemId: 608 },
], 504);
assert.equal(equipmentPacket.length, 22);
assert.equal(equipmentPacket[2], 36);
assert.equal(equipmentPacket.readUInt32LE(8), 42);
assert.deepEqual([0, 1, 2, 3].map(slot => equipmentPacket.readUInt16LE(12 + slot * 2)), [605, 606, 607, 608]);
assert.equal(equipmentPacket.readUInt16LE(20), 504);
const glintEquipmentPacket = createEntityEquipmentPacket(10, 42, [
  { itemId: 605 }, { itemId: 606 }, { itemId: 607 }, { itemId: 608 },
], 504, 0x11);
assert.equal(glintEquipmentPacket.length, 23);
assert.equal(glintEquipmentPacket[22], 0x11);

const movePacket = Buffer.alloc(33, 0xff);
movePacket[0] = 0xb7; movePacket[1] = 1; movePacket[2] = 31;
movePacket[8] = 1; movePacket.writeUInt32LE(0, 9); movePacket.writeUInt16LE(2, 13);
movePacket[15] = 1; movePacket.writeUInt32LE(0, 16); movePacket.writeUInt16LE(8, 20);
movePacket.writeUInt16LE(6, 22);
movePacket[32] = 0;
assert.deepEqual(readContainerMove(movePacket), {
  source: { kind: 1, id: 0, slot: 2 },
  destination: { kind: 1, id: 0, slot: 8 },
  count: 6,
  sourceRevision: 0xffffffff,
  destinationRevision: 0xffffffff,
  operation: 0,
});

const starter = new PlayerInventory();
assert.equal(starter.grant([{ itemId: 2, count: 32 }, { itemId: 5, count: 16 }]), true);
assert.deepEqual(starter.snapshot().slots.slice(0, 2), [
  { itemId: 2, count: 32 },
  { itemId: 5, count: 16 },
]);

const positionedStarter = new PlayerInventory();
const taggedStarterComponents = validateItemComponents({
  type: "compound",
  value: { "game:custom_name": { type: "string", value: "Камень с NBT" } },
});
assert.equal(positionedStarter.grant([
  { itemId: 2, count: 32, slot: 0 },
  { itemId: 2, count: 32, slot: 1, components: taggedStarterComponents },
  { itemId: 2, count: 32, slot: 2 },
]), true);
assert.deepEqual(positionedStarter.snapshot().slots.slice(0, 3).map(slot => [slot.itemId, slot.count]), [
  [2, 32], [2, 32], [2, 32],
]);
assert.equal(positionedStarter.snapshot().slots[0].components, undefined);
assert.equal(itemComponentsEqual(positionedStarter.snapshot().slots[1].components, taggedStarterComponents), true);
assert.equal(positionedStarter.snapshot().slots[2].components, undefined);

const enchantments = validateItemComponents({
  type: "compound",
  value: {
    "game:enchantments": {
      type: "list",
      elementType: "compound",
      value: [{ type: "compound", value: {
        id: { type: "string", value: "game:sharpness" },
        level: { type: "int", value: 3 },
      }}],
    },
    "game:damage": { type: "int", value: 7 },
  },
});
assert.equal(hasEnchantmentGlint(enchantments), true);
assert.equal(hasEnchantmentGlint(validateItemComponents({ type: "compound", value: {
  "minecraft:enchantments": { type: "compound", value: {
    levels: { type: "compound", value: { "minecraft:efficiency": { type: "int", value: 2 } } },
    show_in_tooltip: { type: "byte", value: 0 },
  } },
} })), true);
assert.equal(hasEnchantmentGlint(validateItemComponents({ type: "compound", value: {
  "minecraft:enchantments": { type: "compound", value: {
    levels: { type: "compound", value: {} },
    show_in_tooltip: { type: "byte", value: 1 },
  } },
} })), false);
assert.equal(hasEnchantmentGlint(validateItemComponents({ type: "compound", value: {
  "game:enchantments": { type: "list", elementType: "compound", value: [] },
} })), false);
const reordered = validateItemComponents({
  type: "compound",
  value: {
    "game:damage": { type: "int", value: 7 },
    "game:enchantments": enchantments.value["game:enchantments"],
  },
});
assert.equal(itemComponentsEqual(enchantments, reordered), true);
assert.equal(canonicalTag(enchantments), canonicalTag(reordered));
assert.equal(itemComponentsEqual(decodeItemComponents(encodeItemComponents(enchantments)), enchantments), true);
const tagged = new PlayerInventory();
tagged.add(5, 1, enchantments);
tagged.add(5, 1);
assert.equal(tagged.snapshot().slots[0].count, 1);
assert.equal(tagged.snapshot().slots[1].count, 1);

const { meteorScrapComponents, isMeteorScrap, NETHERITE_SCRAP_ITEM_ID } = require("../dist/meteor-scrap");
const { enchantmentLevel } = require("../dist/enchantments");
assert.equal(hasEnchantmentGlint(meteorScrapComponents()), true);
assert.equal(enchantmentLevel(meteorScrapComponents(), "minecraft:sharpness"), 0);
assert.equal(enchantmentLevel(meteorScrapComponents(), "minecraft:efficiency"), 0);
const oldMeteorComponents = structuredClone(meteorScrapComponents());
delete oldMeteorComponents.value["game:enchantments"];
const upgradedMeteor = new PlayerInventory({ slots: [{
  itemId: NETHERITE_SCRAP_ITEM_ID, count: 1, components: oldMeteorComponents,
}] });
assert.equal(hasEnchantmentGlint(upgradedMeteor.slot(0).components), true);
assert.equal(upgradedMeteor.count(NETHERITE_SCRAP_ITEM_ID, meteorScrapComponents()), 1,
  "Existing Meteor Shards must gain glint and remain sellable");
const migratedMeteor = new PlayerInventory({ slots: [{ itemId: 1900, count: 1 }] });
assert.equal(isMeteorScrap(migratedMeteor.slot(0).itemId, migratedMeteor.slot(0).components), true);
migratedMeteor.add(NETHERITE_SCRAP_ITEM_ID, 1);
assert.equal(migratedMeteor.count(NETHERITE_SCRAP_ITEM_ID), 2);
assert.equal(migratedMeteor.count(NETHERITE_SCRAP_ITEM_ID, meteorScrapComponents()), 1);
assert.equal(migratedMeteor.remove(NETHERITE_SCRAP_ITEM_ID, 1, meteorScrapComponents())?.length, 1);
assert.equal(migratedMeteor.count(NETHERITE_SCRAP_ITEM_ID), 1,
  "Selling the tagged trophy must leave ordinary scrap untouched");

const tools = new PlayerInventory();
tools.add(1101, 2);
assert.deepEqual(tools.snapshot().slots.slice(0, 2), [
  { itemId: 1101, count: 1 },
  { itemId: 1101, count: 1 },
]);

console.log("player inventory tests passed");
