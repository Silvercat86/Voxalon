const assert = require("node:assert/strict");
const { mkdtempSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { DurableItemJournal } = require("../dist/durable-item-journal");
const { recoverAllDurableFurnaces } = require("../dist/durable-item-recovery");

const root = mkdtempSync(path.join(os.tmpdir(), "global-furnace-recovery-"));
const playerState = (marker) => ({ inventory: { revision: marker, selectedHotbarSlot: 0, slots: [] }, equipment: [], equipmentRevision: 0,
  transform: { clientTick: 0, x: 0, y: 64, z: 0, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 }, health: 20, lifeState: "alive" });
const furnace = (marker) => ({ revision: marker, selectedHotbarSlot: 0, slots: [{ itemId: marker, count: 1 }, { itemId: 0, count: 0 }, { itemId: 0, count: 0 }] });
const processing = { burnRemainingMs: 0, burnTotalMs: 0, cookProgressMs: 0, cookTotalMs: 0, activeRecipeKey: "", lastUpdatedAtMs: 1 };

;(async () => {
  try {
    const journal = new DurableItemJournal(path.join(root, "journal.json"));
    const x = { x: 1, y: 64, z: 1 }, y = { x: 2, y: 64, z: 1 };
    // The transaction creators intentionally use interleaved owners. Journal
    // sequence, not login order or player grouping, is the replay authority.
    for (const [id, playerId, position, marker] of [["t1", "A", x, 11], ["t2", "B", y, 22], ["t3", "A", x, 33]])
      journal.begin({ id, kind: "furnace", playerId, createdAt: 1, payload: { state: playerState(marker), position, furnace: furnace(marker), processing } });
    const live = new Map([["1:64:1", true], ["2:64:1", true]]); const applied = []; const saved = []; const drops = new Map();
    const participant = {
      async persistPlayerState(playerId, state) { saved.push(`${playerId}:${state.inventory.revision}`); },
      applyFurnace(position, snapshot) { const key = `${position.x}:${position.y}:${position.z}`; if (!live.get(key)) return false; applied.push(snapshot.revision); return true; },
      async flushFurnaces() {},
      destroyFurnace(position) { live.set(`${position.x}:${position.y}:${position.z}`, false); },
      ensureDrop(drop) { drops.set(drop.durableTransactionId, drop); }, async flushWorld() {}, async flushDrops() {}, anomaly() {},
    };
    const result = await recoverAllDurableFurnaces(journal, participant);
    assert.deepEqual(applied, [11, 22, 33], "Global startup replay preserves durable sequence across players and furnaces");
    assert.deepEqual(saved, ["A:11", "B:22", "A:33"]);
    assert.deepEqual(result, { moves: 3, destroys: 0 });
    assert.equal(journal.ordered().length, 0);
    await recoverAllDurableFurnaces(journal, participant);
    assert.deepEqual(applied, [11, 22, 33], "Resolved global replay is idempotent");

    const destroyJournal = new DurableItemJournal(path.join(root, "destroy.json"));
    destroyJournal.begin({ id: "move", kind: "furnace", playerId: "A", createdAt: 1, payload: { state: playerState(44), position: x, furnace: furnace(44), processing } });
    destroyJournal.begin({ id: "destroy", kind: "furnace_destroy", playerId: "A", createdAt: 1, payload: { position: x,
      drops: [{ itemId: 44, count: 1, x: 1, y: 64, z: 1, createdAt: 1, expiresAt: 2, durableTransactionId: "destroy:0" }] } });
    live.set("1:64:1", true); applied.length = 0;
    await recoverAllDurableFurnaces(destroyJournal, participant);
    assert.deepEqual(applied, [44], "Move is applied before later durable destruction");
    assert.equal(live.get("1:64:1"), false);
    assert.equal(drops.size, 1, "Destroy recovery creates stable drop exactly once");
    const corruptJournal = new DurableItemJournal(path.join(root, "corrupt-order.json"));
    corruptJournal.begin({ id: "destroy-first", kind: "furnace_destroy", playerId: "A", createdAt: 1, payload: { position: x, drops: [] } });
    corruptJournal.begin({ id: "move-after-destroy", kind: "furnace", playerId: "B", createdAt: 1, payload: { state: playerState(55), position: x, furnace: furnace(55), processing } });
    live.set("1:64:1", true); const anomalies = [];
    await recoverAllDurableFurnaces(corruptJournal, { ...participant, anomaly(message) { anomalies.push(message); } });
    assert.equal(live.get("1:64:1"), false);
    assert.ok(anomalies.includes("furnace_move_after_destroy_skipped"), "Corrupt destroy→move order never recreates a furnace");
    console.log("Global ordered furnace startup recovery: OK");
  } finally { rmSync(root, { recursive: true, force: true }); }
})().catch(error => { console.error(error); process.exitCode = 1; });
