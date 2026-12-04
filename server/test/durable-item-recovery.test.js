const assert = require("node:assert/strict");
const { mkdtempSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { DurableItemJournal } = require("../dist/durable-item-journal");
const { beginDurableMutation, completeDurableDeath, completeDurablePickup, completeDurableChest, completeDurableFurnace, completeDurableFurnaceDestroy, finalizeDurableFurnace, recoverDurableFurnaceDestroys, recoverDurableItemsForPlayer, recoverDurableChestsForPlayer, recoverDurableFurnacesForPlayer } = require("../dist/durable-item-recovery");

const root = mkdtempSync(path.join(os.tmpdir(), "durable-item-recovery-"));
const state = { inventory: { revision: 1, selectedHotbarSlot: 0, slots: [] }, equipment: [], equipmentRevision: 0,
  transform: { clientTick: 0, x: 1, y: 2, z: 3, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 }, health: 0, lifeState: "dead" };
;(async () => {
try {
  // Death, pickup and chest all use the same begin/rollback boundary. An intent-write
  // failure must leave the live participant exactly as it was before mutation.
  for (const kind of ["death", "pickup", "chest", "furnace"]) {
    const runtime = { value: 10 };
    const failingJournal = { begin() { throw new Error("injected intent write failure"); } };
    assert.throws(() => beginDurableMutation(failingJournal, () => {
      runtime.value++;
      return { transaction: { id: `${kind}-failed`, kind, playerId: "p", createdAt: 0, payload: {} }, result: undefined };
    }, () => { runtime.value = 10; }));
    assert.equal(runtime.value, 10, `${kind} begin failure must restore runtime state`);
  }
  const journal = new DurableItemJournal(path.join(root, "journal.json"));
  const drops = new Map(); let persisted = 0; let failDropFlush = true; let failPlayerPersist = false;
  const participant = {
    applyPlayerState(runtime, target) { runtime.state = target; },
    async persistPlayer() { persisted++; if (failPlayerPersist) { failPlayerPersist = false; throw new Error("injected player write failure"); } },
    ensureDrop(drop) { drops.set(drop.durableTransactionId, drop); },
    removeDrop(id) { drops.delete(id); },
    async flushDrops() { if (failDropFlush) { failDropFlush = false; throw new Error("injected drop write failure"); } },
  };
  const death = { id: "death", kind: "death", playerId: "p", createdAt: 1, payload: { state, drops: [{ itemId: 2, count: 3, x: 1, y: 2, z: 3, createdAt: 1, expiresAt: 100, durableTransactionId: "death:0" }] } };
  journal.begin(death);
  await assert.rejects(() => completeDurableDeath(journal, death, {}, participant));
  assert.equal(new DurableItemJournal(path.join(root, "journal.json")).forPlayer("p", "death").length, 1);
  const runtime = {};
  await recoverDurableItemsForPlayer(journal, "p", runtime, participant);
  await recoverDurableItemsForPlayer(journal, "p", runtime, participant);
  assert.equal(runtime.state.lifeState, "dead");
  assert.equal(drops.size, 1);
  assert.equal(journal.forPlayer("p", "death").length, 0);
  const pickup = { id: "pickup", kind: "pickup", playerId: "p", createdAt: 2, payload: { state: { ...state, health: 20, lifeState: "alive" }, removedDropId: "death:0" } };
  journal.begin(pickup);
  failPlayerPersist = true;
  await assert.rejects(() => completeDurablePickup(journal, pickup, runtime, participant));
  await recoverDurableItemsForPlayer(journal, "p", runtime, participant);
  assert.equal(drops.size, 0);
  assert.equal(journal.forPlayer("p", "pickup").length, 0);
  let failChestFlush = true;
  const chestParticipant = {
    applyPlayerState(runtime, target) { runtime.state = target; },
    async persistPlayer() {},
    applyChest(position, snapshot) { runtime.chest = { position, snapshot }; },
    async flushChests() { if (failChestFlush) { failChestFlush = false; throw new Error("injected chest write failure"); } },
  };
  const chest = { id: "chest", kind: "chest", playerId: "p", createdAt: 3,
    payload: { state, position: { x: 4, y: 5, z: 6 }, chest: { revision: 2, selectedHotbarSlot: 0, slots: [{ itemId: 2, count: 1 }] } } };
  journal.begin(chest);
  await assert.rejects(() => completeDurableChest(journal, chest, runtime, chestParticipant));
  await recoverDurableChestsForPlayer(journal, "p", runtime, chestParticipant);
  await recoverDurableChestsForPlayer(journal, "p", runtime, chestParticipant);
  assert.equal(runtime.chest.snapshot.revision, 2);
  assert.equal(journal.forPlayer("p", "chest").length, 0);
  let failFurnaceFlush = true;
  const furnaceParticipant = {
    applyPlayerState(runtime, target) { runtime.state = target; },
    async persistPlayer() {},
    applyFurnace(position, snapshot, processing) { runtime.furnace = { position, snapshot, processing }; },
    async flushFurnaces() { if (failFurnaceFlush) { failFurnaceFlush = false; throw new Error("injected furnace write failure"); } },
  };
  const furnace = { id: "furnace", kind: "furnace", playerId: "p", createdAt: 4,
    payload: { state, position: { x: 7, y: 8, z: 9 }, furnace: { revision: 4, selectedHotbarSlot: 0,
      slots: [{ itemId: 13, count: 1 }, { itemId: 1802, count: 1 }, { itemId: 0, count: 0 }] },
    processing: { burnRemainingMs: 70000, burnTotalMs: 80000, cookProgressMs: 1000, cookTotalMs: 10000,
      activeRecipeKey: "minecraft:smelt_iron_ore", lastUpdatedAtMs: 1000 } } };
  journal.begin(furnace);
  await assert.rejects(() => completeDurableFurnace(journal, furnace, runtime, furnaceParticipant));
  await recoverDurableFurnacesForPlayer(journal, "p", runtime, furnaceParticipant);
  await recoverDurableFurnacesForPlayer(journal, "p", runtime, furnaceParticipant);
  assert.equal(runtime.furnace.snapshot.revision, 4);
  assert.equal(runtime.furnace.processing.burnRemainingMs, 70000);
  assert.equal(journal.forPlayer("p", "furnace").length, 0);
  // The live server has already applied its post-state before it begins the
  // journal commit. A normal completion must not restore this transaction's
  // older snapshot over a subsequent runtime mutation.
  let normalApplyCalls = 0;
  const normal = { ...furnace, id: "furnace-normal" };
  journal.begin(normal);
  await finalizeDurableFurnace(journal, normal, runtime, {
    ...furnaceParticipant,
    applyPlayerState() { normalApplyCalls++; },
    applyFurnace() { normalApplyCalls++; },
    async flushFurnaces() {},
  });
  assert.equal(normalApplyCalls, 0, "Normal durable completion must not reapply a stale snapshot");
  assert.equal(journal.forPlayer("p", "furnace").length, 0);
  const destroyed = []; const durableDrops = new Map(); let failDestroyFlush = true;
  const destroy = { id: "furnace-destroy", kind: "furnace_destroy", playerId: "p", createdAt: 5, payload: {
    position: { x: 7, y: 8, z: 9 }, drops: [{ itemId: 1803, count: 1, x: 7.5, y: 8.5, z: 9.5,
      createdAt: 5, expiresAt: 100, durableTransactionId: "furnace-destroy:0" }],
  } };
  const destroyParticipant = {
    destroyFurnace(position) { destroyed.push(JSON.stringify(position)); },
    ensureDrop(drop) { if (!durableDrops.has(drop.durableTransactionId)) durableDrops.set(drop.durableTransactionId, drop); },
    async flushWorld() { if (failDestroyFlush) { failDestroyFlush = false; throw new Error("injected destroy world flush failure"); } },
    async flushDrops() {},
  };
  journal.begin(destroy);
  await assert.rejects(() => completeDurableFurnaceDestroy(journal, destroy, destroyParticipant));
  await recoverDurableFurnaceDestroys(journal, destroyParticipant);
  await recoverDurableFurnaceDestroys(journal, destroyParticipant);
  assert.equal(durableDrops.size, 1, "Furnace destroy recovery must create each drop exactly once");
  assert.equal(journal.all("furnace_destroy").length, 0);

  // Fault-inject every asynchronous durable-move boundary.  Normal flow never
  // reapplies a snapshot, but restart recovery intentionally does and must be
  // idempotent no matter which boundary was interrupted.
  for (const phase of ["after_intent", "after_runtime", "player_persist", "furnace_flush", "before_commit", "after_commit"]) {
    const phaseJournal = new DurableItemJournal(path.join(root, `move-${phase}.json`));
    const phaseRuntime = { state: { marker: "live" }, furnace: undefined };
    const phaseTransaction = { ...furnace, id: `move-${phase}` };
    let injectedFailure = false;
    const phaseParticipant = {
      applyPlayerState(runtime, target) { runtime.state = target; },
      async persistPlayer() { if (phase === "player_persist" && !injectedFailure) { injectedFailure = true; throw new Error("injected player persist failure"); } },
      applyFurnace(position, snapshot, processing) { phaseRuntime.furnace = { position, snapshot, processing }; },
      async flushFurnaces() { if (phase === "furnace_flush" && !injectedFailure) { injectedFailure = true; throw new Error("injected furnace flush failure"); } },
    };
    phaseJournal.begin(phaseTransaction);
    if (phase === "after_runtime") phaseRuntime.state = phaseTransaction.payload.state;
    if (phase === "before_commit") {
      const commit = phaseJournal.commit.bind(phaseJournal); let fail = true;
      phaseJournal.commit = id => { if (fail) { fail = false; throw new Error("injected commit failure"); } commit(id); };
    }
    if (phase !== "after_intent" && phase !== "after_runtime") {
      if (phase === "after_commit") await finalizeDurableFurnace(phaseJournal, phaseTransaction, phaseRuntime, phaseParticipant);
      else await assert.rejects(() => finalizeDurableFurnace(phaseJournal, phaseTransaction, phaseRuntime, phaseParticipant));
    }
    await recoverDurableFurnacesForPlayer(phaseJournal, "p", phaseRuntime, phaseParticipant);
    await recoverDurableFurnacesForPlayer(phaseJournal, "p", phaseRuntime, phaseParticipant);
    assert.equal(phaseJournal.forPlayer("p", "furnace").length, 0, `${phase}: move journal must be committed after idempotent recovery`);
    if (phase !== "after_commit")
      assert.equal(phaseRuntime.furnace?.snapshot?.slots?.[2]?.count, 0, `${phase}: recovery preserves exactly one furnace snapshot`);
  }

  // Same phase matrix for destruction. Stable transaction-derived IDs turn a
  // repeated recovery into an exactly-once drop upsert rather than a duplicate.
  for (const phase of ["after_intent", "after_air", "after_entity_remove", "after_drop", "world_flush", "drops_flush", "before_commit", "after_commit"]) {
    const phaseJournal = new DurableItemJournal(path.join(root, `destroy-${phase}.json`));
    const phaseTransaction = { ...destroy, id: `destroy-${phase}`, payload: { ...destroy.payload,
      drops: [{ ...destroy.payload.drops[0], durableTransactionId: `destroy-${phase}:0` }] } };
    const phaseDrops = new Map(); let removed = false;
    const phaseParticipant = {
      destroyFurnace() {
        if (phase === "after_air" && !removed) { removed = true; throw new Error("injected after-air failure"); }
        removed = true;
        if (phase === "after_entity_remove") throw new Error("injected after-entity-remove failure");
      },
      ensureDrop(drop) {
        phaseDrops.set(drop.durableTransactionId, drop);
        if (phase === "after_drop" && phaseDrops.size === 1) throw new Error("injected after-drop failure");
      },
      async flushWorld() { if (phase === "world_flush") throw new Error("injected world flush failure"); },
      async flushDrops() { if (phase === "drops_flush") throw new Error("injected drops flush failure"); },
    };
    phaseJournal.begin(phaseTransaction);
    if (phase === "before_commit") {
      const commit = phaseJournal.commit.bind(phaseJournal); let fail = true;
      phaseJournal.commit = id => { if (fail) { fail = false; throw new Error("injected commit failure"); } commit(id); };
    }
    if (phase !== "after_intent") {
      if (phase === "after_commit") await completeDurableFurnaceDestroy(phaseJournal, phaseTransaction, phaseParticipant);
      else await assert.rejects(() => completeDurableFurnaceDestroy(phaseJournal, phaseTransaction, phaseParticipant));
    }
    // A failure that happens after a synchronous destroy must become harmless
    // on the next pass; emulate the one-shot I/O fault being repaired.
    await recoverDurableFurnaceDestroys(phaseJournal, { ...phaseParticipant,
      destroyFurnace() { removed = true; }, ensureDrop(drop) { phaseDrops.set(drop.durableTransactionId, drop); },
      async flushWorld() {}, async flushDrops() {},
    });
    await recoverDurableFurnaceDestroys(phaseJournal, { ...phaseParticipant,
      destroyFurnace() { removed = true; }, ensureDrop(drop) { phaseDrops.set(drop.durableTransactionId, drop); },
      async flushWorld() {}, async flushDrops() {},
    });
    assert.equal(phaseDrops.size, 1, `${phase}: destruction recovery must preserve exactly one drop`);
    assert.equal(phaseJournal.all("furnace_destroy").length, 0, `${phase}: destruction journal must be committed`);
  }
  assert.ok(persisted >= 3);
  console.log("Durable death and pickup recovery: OK");
} finally { rmSync(root, { recursive: true, force: true }); }
})().catch(error => { console.error(error); process.exitCode = 1; });
