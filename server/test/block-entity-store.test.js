const { mkdtempSync, readFileSync, rmSync, writeFileSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { BlockEntityStore } = require("../dist/block-entity-store");

const directory = mkdtempSync(path.join(os.tmpdir(), "block-entities-"));
const position = { x: -17, y: 64, z: 513 };
try {
  const first = new BlockEntityStore(directory);
  const chest = first.ensureChest(position);
  chest.slots[4] = { itemId: 5, count: 23 };
  chest.revision = 7;
  const furnacePosition = { x: -16, y: 64, z: 513 };
  const furnace = first.ensureFurnace(furnacePosition);
  furnace.slots[0] = { itemId: 13, count: 2 };
  furnace.slots[1] = { itemId: 1802, count: 1 };
  furnace.state.burnRemainingMs = 32000;
  furnace.state.burnTotalMs = 80000;
  furnace.state.cookProgressMs = 4500;
  furnace.state.cookTotalMs = 10000;
  furnace.state.activeRecipeKey = "minecraft:smelt_iron_ore";
  furnace.state.lastUpdatedAtMs = 123456;
  first.markChanged(furnacePosition);
  first.markChanged(position);
  first.flush();
  const regionPath = path.join(directory, "r.-1.1.json");
  if (JSON.parse(readFileSync(regionPath, "utf8")).version !== 2)
    throw new Error("Block entity region was not written in extensible format 2");

  const second = new BlockEntityStore(directory);
  const restored = second.getChest(position);
  if (restored === undefined || restored.revision !== 7 || restored.slots.length !== 18 ||
      restored.slots[4].itemId !== 5 || restored.slots[4].count !== 23 || restored.slots[0].itemId !== 0) {
    throw new Error("Sparse chest state was not restored from its block-entity region");
  }
  const restoredFurnace = second.getFurnace(furnacePosition);
  if (restoredFurnace === undefined || restoredFurnace.slots[0].itemId !== 13 || restoredFurnace.slots[1].itemId !== 1802 ||
      restoredFurnace.state.burnRemainingMs !== 32000 || restoredFurnace.state.cookProgressMs !== 4500 ||
      restoredFurnace.state.activeRecipeKey !== "minecraft:smelt_iron_ore" || !Number.isFinite(restoredFurnace.state.lastUpdatedAtMs) ||
      restoredFurnace.state.lastUpdatedAtMs === 123456)
    throw new Error("Furnace slots and processing state were not restored");
  second.remove(position);
  second.flush();
  const third = new BlockEntityStore(directory);
  if (third.getChest(position) !== undefined) throw new Error("Removed chest was restored");

  const legacyPosition = { x: 1, y: 70, z: 1 };
  writeFileSync(path.join(directory, "r.0.0.json"), JSON.stringify({ version: 1, entities: [{
    version: 1, type: "minecraft:chest", ...legacyPosition, revision: 3, size: 27,
    slots: [{ slot: 2, itemId: 17, count: 2 }, { slot: 3, itemId: 1900, count: 1 },
      { slot: 26, itemId: 5, count: 4 }],
  }] }));
  const migrated = new BlockEntityStore(directory);
  const migratedChest = migrated.getChest(legacyPosition);
  if (migratedChest?.slots.length !== 18 || migratedChest.slots[2].count !== 2 || migratedChest.slots[0].itemId !== 5 ||
      migratedChest.slots[0].count !== 4) throw new Error("Legacy chest migration failed");
  const { isMeteorScrap } = require("../dist/meteor-scrap");
  if (!isMeteorScrap(migratedChest.slots[3].itemId, migratedChest.slots[3].components))
    throw new Error("Legacy Meteor Shard in a chest was not migrated to tagged scrap");
  if (migrated.removeLoadedOrphans(() => 0) !== 1) throw new Error("Orphan block entity was not removed");
  migrated.flush();
  if (JSON.parse(readFileSync(path.join(directory, "r.0.0.json"), "utf8")).entities.length !== 0)
    throw new Error("Removed orphan remained persisted");

  // Bad sparse records are isolated to their invalid furnace slots instead of
  // taking down region hydration or producing a ghost stack on the next save.
  const corruptPosition = { x: 2, y: 70, z: 2 };
  writeFileSync(path.join(directory, "r.0.0.json"), JSON.stringify({ version: 2, entities: [{
    version: 1, type: "minecraft:furnace", ...corruptPosition, revision: 4,
    data: { size: 3, slots: [
      { slot: 0, itemId: 999999, count: 1 },
      { slot: 1, itemId: 1802, count: 65 },
      { slot: 2, itemId: 1803, count: 1 },
    ], burnRemainingMs: -2, cookProgressMs: Number.NaN },
  }] }));
  const sanitizedStore = new BlockEntityStore(directory);
  const sanitized = sanitizedStore.getFurnace(corruptPosition);
  if (sanitized === undefined || sanitized.slots[0].itemId !== 0 || sanitized.slots[1].itemId !== 0 ||
      sanitized.slots[2].itemId !== 1803 || sanitized.state.burnRemainingMs !== 0)
    throw new Error("Corrupt persisted furnace state was not safely sanitized");
  console.log("Block entity sparse region persistence: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
