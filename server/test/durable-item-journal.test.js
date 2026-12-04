const assert = require("node:assert/strict");
const { mkdtempSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { DurableItemJournal } = require("../dist/durable-item-journal");

const root = mkdtempSync(path.join(os.tmpdir(), "durable-item-journal-"));
try {
  const file = path.join(root, "journal.json");
  const journal = new DurableItemJournal(file);
  journal.begin({ id: "death-1", kind: "death", playerId: "player", payload: { drops: [2] }, createdAt: 1 });
  journal.begin({ id: "pickup-2", kind: "pickup", playerId: "other", payload: {}, createdAt: 1 });
  assert.deepEqual(journal.ordered().map(value => value.id), ["death-1", "pickup-2"], "Journal sequence is a global durable order, not a timestamp/player grouping");
  assert.ok(journal.ordered()[0].sequence < journal.ordered()[1].sequence);
  assert.equal(new DurableItemJournal(file).forPlayer("player", "death").length, 1);
  journal.commit("death-1");
  assert.equal(new DurableItemJournal(file).forPlayer("player", "death").length, 0);
  const failing = new DurableItemJournal(path.join(root, "failing.json"));
  failing.persist = () => { throw new Error("injected intent write failure"); };
  assert.throws(() => failing.begin({ id: "failed", kind: "pickup", playerId: "player", payload: {}, createdAt: 2 }));
  assert.equal(failing.forPlayer("player", "pickup").length, 0,
    "a failed intent write must not remain recoverable only in memory");
  console.log("Durable item transaction journal: OK");
} finally { rmSync(root, { recursive: true, force: true }); }
