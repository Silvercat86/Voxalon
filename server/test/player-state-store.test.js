const assert = require("node:assert/strict");
const { mkdtemp, readFile, rm, writeFile } = require("node:fs/promises");
const os = require("node:os");
const path = require("node:path");
const { InventoryStore } = require("../dist/inventory-store");
const { PlayerInventory } = require("../dist/player-inventory");
const { PlayerStateStore, defaultSpawnTransform } = require("../dist/player-state-store");
const { capturePersistentPlayer } = require("../dist/application/player-runtime-service");

(async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "player-state-store-"));
  try {
    assert.deepEqual(defaultSpawnTransform(), {
      clientTick: 0, x: 800, y: 100, z: 800,
      velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0,
    });
    assert.deepEqual(capturePersistentPlayer({
      inventory: new PlayerInventory(), equipment: [], equipmentRevision: 0, health: 20, coins: 7, rubies: 2, lifeState: "alive",
    }).transform, defaultSpawnTransform());
    let shouldFail = true;
    const store = new PlayerStateStore(root, new InventoryStore(root), async (file, contents) => {
      if (shouldFail) {
        shouldFail = false;
        throw new Error("injected player-state write failure");
      }
      await writeFile(file, contents);
    });
    const state = {
      inventory: new PlayerInventory(), equipment: [], equipmentRevision: 0,
      transform: { clientTick: 0, x: 1, y: 2, z: 3, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 },
      health: 20, coins: 55, rubies: 4, lifeState: "alive",
    };

    await assert.rejects(store.save("player", state), /injected player-state write failure/);
    await assert.rejects(store.flush(), /injected player-state write failure/);
    await store.save("player", state);
    await store.flush();
    const saved = JSON.parse(await readFile(path.join(root, "player.json"), "utf8"));
    assert.equal(saved.transform.x, 1);
    assert.equal(saved.coins, 55);
    assert.equal(saved.rubies, 4);

    const freshDirectory = path.join(root, "fresh");
    const fresh = new PlayerStateStore(freshDirectory, new InventoryStore(freshDirectory), undefined, 9_999_999);
    assert.equal((await fresh.load("new-player")).coins, 9_999_999);
    assert.equal((await fresh.load("new-player")).coins, 9_999_999,
      "The test balance must persist instead of being granted again on login");

    let coalescedWrites = 0;
    const coalesced = new PlayerStateStore(root, new InventoryStore(root), async (file, contents) => {
      coalescedWrites++;
      await writeFile(file, contents);
    });
    coalesced.schedule("coalesced", state);
    state.transform.x = 2;
    coalesced.schedule("coalesced", state);
    state.transform.x = 3;
    coalesced.schedule("coalesced", state);
    await coalesced.flush();
    assert.equal(coalescedWrites, 1);
    assert.equal(JSON.parse(await readFile(path.join(root, "coalesced.json"), "utf8")).transform.x, 3);
    console.log("Player state save failure propagation and queue recovery: OK");
  } finally {
    await rm(root, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
