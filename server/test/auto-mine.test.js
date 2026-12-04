const assert = require("node:assert/strict");
const { mkdtempSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { AutoMineSystem, containsAutoMineBlock, intersectsAutoMinePlayer,
  loadAutoMines, planAutoMineFill, formatAutoMineRemaining } = require("../dist/auto-mine");

(async () => {
  const [mine] = loadAutoMines(path.join(__dirname, "fixtures", "auto-mine.json"));
  assert.equal(mine.id, "fixture:auto_mine");
  const plan = planAutoMineFill(mine, () => 0.5);
  assert.equal(plan.length, 13 * 13 * 8);
  const counts = new Map();
  for (const change of plan) {
    assert.ok(containsAutoMineBlock(mine, change.position));
    counts.set(change.voxel, (counts.get(change.voxel) ?? 0) + 1);
  }
  assert.equal(counts.get(2) + counts.get(8), 676);
  assert.equal(counts.get(13), 203);
  assert.equal(counts.get(12), 203);
  assert.equal(counts.get(18), 135);
  assert.equal(counts.get(19), 135);
  assert.equal(containsAutoMineBlock(mine, { x: -1, y: 10, z: 6 }), false);
  assert.equal(containsAutoMineBlock(mine, { x: 6, y: 18, z: 6 }), false);
  assert.equal(intersectsAutoMinePlayer(mine, { x: 6.5, y: 17.1, z: 6.5 }), true);
  assert.equal(intersectsAutoMinePlayer(mine, { x: 6.5, y: 18, z: 6.5 }), true);
  assert.equal(intersectsAutoMinePlayer(mine, { x: 6.5, y: 19, z: 6.5 }), false);
  assert.equal(formatAutoMineRemaining(601000, 1000), "10:00");
  assert.equal(formatAutoMineRemaining(601000, 2000), "09:59");
  assert.equal(formatAutoMineRemaining(601000, 601000), "00:00");
  assert.equal(formatAutoMineRemaining(4_201_000, 1000), "1:10:00");

  const directory = mkdtempSync(path.join(os.tmpdir(), "auto-mine-test-"));
  try {
    const statePath = path.join(directory, "state.json");
    const system = new AutoMineSystem([mine], statePath);
    let refreshes = 0;
    const refresh = async () => { refreshes++; };
    await system.tick(1000, refresh);
    assert.equal(system.nextRefreshAt(mine.id), 601000);
    await system.tick(2000, refresh);
    assert.equal(refreshes, 1);
    await new AutoMineSystem([mine], statePath).tick(3000, refresh);
    assert.equal(refreshes, 1);
    await system.tick(601000, refresh);
    assert.equal(refreshes, 2);
    assert.equal(system.nextRefreshAt(mine.id), 1201000);
    await new AutoMineSystem([{ ...mine, refreshIntervalSeconds: 300 }], statePath).tick(602000, refresh);
    assert.equal(refreshes, 3);
  } finally { rmSync(directory, { recursive: true, force: true }); }
  console.log("Auto mine bounds, mix and durable refresh schedule: OK");
})().catch(error => { console.error(error); process.exitCode = 1; });
