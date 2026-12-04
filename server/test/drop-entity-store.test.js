const { mkdtempSync, rmSync, writeFileSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { DropEntityStore } = require("../dist/drop-entity-store");
const { isMeteorScrap } = require("../dist/meteor-scrap");

const directory = mkdtempSync(path.join(os.tmpdir(), "drop-entities-"));
const file = path.join(directory, "drops.json");
try {
  const first = new DropEntityStore(file, 10_000);
  const delayed = first.spawn(17, 1, 20, 2, 3).drop;
  if (first.canPickup(delayed, 1, delayed.createdAt + 499)) throw new Error("Pickup delay was ignored");
  if (!first.canPickup(delayed, 1, delayed.createdAt + 500)) throw new Error("Pickup delay did not expire");
  const initial = first.spawn(5, 20, 1, 2, 3, undefined, 0).drop;
  const replacement = first.spawn(5, 10, 1.5, 2, 3, undefined, 0);
  const merged = replacement.drop;
  if (merged.id === initial.id || merged.count !== 30 || first.all().length !== 2 ||
      !replacement.removedIds.includes(initial.id) || merged.x !== 1.5)
    throw new Error("New drop did not collect the nearby stack at its own position");
  const distant = first.spawn(5, 1, 1024, 2, 1024, undefined, 0).drop;
  const nearby = first.nearby(1, 2, 3, 2);
  if (!nearby.some(drop => drop.id === merged.id) || nearby.some(drop => drop.id === distant.id))
    throw new Error("Spatial drop lookup leaked a distant cell");
  const radiusAnchor = first.spawn(5, 1, 200, 2, 3, undefined, 0).drop;
  const noMerge = first.spawn(5, 1, 205.1, 2, 3, undefined, 0).drop;
  if (noMerge.count !== 1 || !first.get(radiusAnchor.id))
    throw new Error("Stacks merged beyond the five-block spawn radius");
  const atFive = first.spawn(5, 1, 205, 2, 3, undefined, 0).drop;
  if (atFive.count !== 3) throw new Error("New drop did not absorb stacks within five blocks");
  const pileA = first.spawn(5, 30, 100, 2, 3, undefined, 0).drop;
  const pileB = first.spawn(5, 25, 100.2, 2, 3, undefined, 0);
  if (pileB.drop.count !== 55 || !pileB.removedIds.includes(pileA.id))
    throw new Error("New drop did not absorb an entire nearby stack");
  const fullPile = first.spawn(5, 18, 100.4, 2, 3, undefined, 0);
  if (fullPile.drop.count !== 64 || fullPile.updated.length !== 1 ||
      fullPile.updated[0].id !== pileB.drop.id || fullPile.updated[0].count !== 9)
    throw new Error("New drop did not take only the amount needed to fill a stack");
  const nextPile = first.spawn(5, 10, 100.5, 2, 3, undefined, 0);
  if (nextPile.drop.count !== 19 || nextPile.removedIds.includes(fullPile.drop.id) ||
      first.get(fullPile.drop.id).x !== 100.4)
    throw new Error("A full pile moved or absorbed more drops");
  const anotherFullPile = first.spawn(5, 45, 100.6, 2, 3, undefined, 0);
  if (anotherFullPile.drop.count !== 64 || anotherFullPile.drop.x !== 100.6 ||
      first.get(fullPile.drop.id).x !== 100.4)
    throw new Error("Full piles did not remain at separate completion points");
  const tagged = { type: "compound", value: { "test:variant": { type: "int", value: 1 } } };
  const otherTag = { type: "compound", value: { "test:variant": { type: "int", value: 2 } } };
  first.spawn(5, 3, 300, 2, 3, tagged, 0, 10);
  const incompatible = first.spawn(5, 2, 300.1, 2, 3, otherTag, 0, 10).drop;
  const otherOwner = first.spawn(5, 2, 300.2, 2, 3, tagged, 0, 11).drop;
  if (incompatible.count !== 2 || otherOwner.count !== 2)
    throw new Error("NBT or owner-incompatible drops were absorbed");
  const owned = first.spawn(17, 1, 30, 2, 3, undefined, 500, 42).drop;
  if (first.canPickup(owned, 7, owned.createdAt + 1000)) throw new Error("Owner protection was ignored");
  if (!first.canPickup(owned, 42, owned.createdAt + 500)) throw new Error("Owner could not collect its drop");
  if (!first.canPickup(owned, 7, owned.createdAt + 1500)) throw new Error("Owner protection did not expire");
  const flightA = first.spawn(5, 1, 40, 2, 3, undefined, 2000, 9, { vx: 0, vy: 0, vz: 0 }).drop;
  const flightB = first.spawn(5, 1, 45.1, 2, 3, undefined, 2000, 9, { vx: -.27, vy: 0, vz: 0 }).drop;
  if (first.get(flightA.id) === undefined) throw new Error("Distant thrown drops merged at spawn");
  let didMerge = false;
  for (let tick = 0; tick < 30; tick++) {
    const result = first.step(() => false);
    didMerge ||= result.merged.some(entry => entry.removedId === flightA.id || entry.removedId === flightB.id);
  }
  if (!didMerge) throw new Error("Thrown drops never merged during flight");
  const voidDrop = first.spawn(17, 1, 800, -15.9, 800, undefined, 0,
    undefined, { vx: 0, vy: -.5, vz: 0 }).drop;
  const voidStep = first.step(() => false);
  if (!voidStep.removed.includes(voidDrop.id) || first.get(voidDrop.id) !== undefined)
    throw new Error("Drop below the world must despawn and leave the spatial index");
  void first.flush().then(async () => {
    const restored = new DropEntityStore(file, 10_000);
    if (!restored.all().some(drop => drop.count === 64)) throw new Error("Persisted drop was not restored");
    const distantPosition = restored.get(distant.id);
    if (!distantPosition || !restored.nearby(distantPosition.x, distantPosition.y, distantPosition.z, 2)
        .some(drop => drop.id === distant.id))
      throw new Error("Restored drops were not added to the spatial index");
    const expiring = restored.spawn(17, 1, 20, 2, 3).drop;
    if (!restored.expire(expiring.expiresAt).includes(expiring.id)) throw new Error("Drop expiration failed");
    let release;
    const pending = new DropEntityStore(path.join(directory, "async-drops.json"), 10_000, () => new Promise(resolve => { release = resolve; }));
    pending.spawn(2, 1, 0, 0, 0, undefined, 0);
    let settled = false;
    const write = pending.flush().then(() => { settled = true; });
    if (settled) throw new Error("Drop persistence blocked before the asynchronous writer yielded");
    await new Promise(resolve => setImmediate(resolve));
    release();
    await write;
    const legacyFile = path.join(directory, "legacy-meteor-drop.json");
    writeFileSync(legacyFile, JSON.stringify({ version: 1, nextId: 2, drops: [{
      id: 1, itemId: 1900, count: 1, x: 0, y: 2, z: 0,
      createdAt: Date.now(), expiresAt: Date.now() + 10_000,
    }] }));
    const legacy = new DropEntityStore(legacyFile);
    if (!isMeteorScrap(legacy.get(1)?.itemId, legacy.get(1)?.components))
      throw new Error("Saved Meteor Shard drop was not migrated to tagged scrap");
  }).then(() => {
    console.log("Drop entity merge, persistence and asynchronous flush: OK");
  }).catch(error => {
    console.error(error); process.exitCode = 1;
  }).finally(() => {
    rmSync(directory, { recursive: true, force: true });
  });
} catch (error) {
  rmSync(directory, { recursive: true, force: true });
  throw error;
}
