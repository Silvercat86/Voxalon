const assert = require("node:assert/strict");
const { readFileSync, mkdtempSync, rmSync } = require("node:fs");
const { join } = require("node:path");
const { tmpdir } = require("node:os");
const { ClaimStore } = require("../dist/claim-store");
const { KnownPlayerStore } = require("../dist/application/known-player-store");
const { regionUiV2PackForPlayer, playerActionToken } = require("../dist/application/region-ui-v2");
const { performRegionUiV2Action } = require("../dist/application/region-ui-v2-actions");
const { validatePrimitiveUiPack, resolvePrimitiveUiAction } = require("../dist/application/primitive-ui-pack");

const base = validatePrimitiveUiPack(JSON.parse(readFileSync(join(__dirname, "../content/ServerUi/pack.json"))));
const directory = mkdtempSync(join(tmpdir(), "region-ui-v2-"));
try {
  const claims = new ClaimStore(join(directory, "claims.json"));
  const known = new KnownPlayerStore(join(directory, "players.json"));
  for (const [id, name] of [["owner", "Owner"], ["member", "Member"], ["candidate", "Candidate"], ["other", "Other"]])
    known.observe(id, name);
  assert.equal(new KnownPlayerStore(join(directory, "players.json")).all().length, 4);
  assert.equal(claims.create({ center: { x: 10, y: 20, z: 30 }, tier: "gold", ownerId: "owner",
    memberIds: ["member"] }), "created");
  const state = { regionPage: 0, memberPage: 0, candidatePage: 0, query: "" };
  const pack = () => regionUiV2PackForPlayer(base, "owner", claims.all(), known.all(), state);
  const checked = validatePrimitiveUiPack({ format: 1, ...pack() });
  const window = id => checked.windows.find(value => value.id === id);
  assert.equal(window("server.regions").primitives.find(value => value.id === "list.region.0").selection,
    "10,20,30");
  assert.deepEqual(resolvePrimitiveUiAction(checked, { windowId: "server.regions", revision: 3,
    actionId: "regions.open.0", selection: "10,20,30" }, 3),
  { actionId: "regions.open.0", selection: "10,20,30" });
  assert.equal(performRegionUiV2Action(state, "owner", "regions.open.0", "10,20,30", claims, known.all()).openWindowId,
    "server.region.details");
  assert.equal(performRegionUiV2Action(state, "other", "regions.remove.0", playerActionToken("member"), claims, known.all()).kind,
    "rejected");
  assert.equal(performRegionUiV2Action(state, "owner", "regions.remove.0", playerActionToken("member"), claims, known.all()).kind,
    "handled");
  const modalPack = validatePrimitiveUiPack({ format: 1, ...pack() });
  assert.equal(modalPack.windows.find(value => value.id === "server.region.details").modalPrimitives.length, 4);
  assert.equal(resolvePrimitiveUiAction(modalPack, { windowId: "server.region.details", revision: 4,
    actionId: "regions.remove.0", selection: playerActionToken("member") }, 4), "rejected");
  assert.equal(performRegionUiV2Action(state, "owner", "regions.cancel", "", claims, known.all()).kind, "handled");
  assert.equal(state.pending, undefined);
  performRegionUiV2Action(state, "owner", "regions.remove.0", playerActionToken("member"), claims, known.all());
  assert.equal(performRegionUiV2Action(state, "owner", "regions.confirmRemove", "", claims, known.all()).membershipChanged,
    true);
  assert.deepEqual(claims.atCore({ x: 10, y: 20, z: 30 }).memberIds, []);
  performRegionUiV2Action(state, "owner", "regions.search", "candi", claims, known.all());
  const filtered = validatePrimitiveUiPack({ format: 1, ...pack() });
  const results = filtered.windows.find(value => value.id === "server.region.add").primitives;
  assert.equal(results.find(value => value.id === "add.select.0").selection, playerActionToken("candidate"));
  assert.equal(results.some(value => value.selection === playerActionToken("other")), false);
  assert.deepEqual(resolvePrimitiveUiAction(filtered, { windowId: "server.region.add", revision: 5,
    actionId: "regions.search", selection: "candidate" }, 5),
  { actionId: "regions.search", selection: "candidate" });
  performRegionUiV2Action(state, "owner", "regions.select.0", playerActionToken("candidate"), claims, known.all());
  assert.equal(performRegionUiV2Action(state, "owner", "regions.confirmAdd", "", claims, known.all()).membershipChanged,
    true);
  assert.deepEqual(claims.atCore({ x: 10, y: 20, z: 30 }).memberIds, ["candidate"]);
  assert.equal(performRegionUiV2Action(state, "owner", "regions.select.0", playerActionToken("candidate"), claims, known.all()).kind,
    "rejected");
  const many = Array.from({ length: 7 }, (_, index) => ({ ownerId: "owner",
    center: { x: index * 30, y: 20, z: 0 }, tier: "gold", memberIds: [] }));
  const firstPage = regionUiV2PackForPlayer(base, "owner", many, known.all(), state)
    .windows.find(value => value.id === "server.regions");
  assert.equal(firstPage.primitives.filter(value => value.id.startsWith("list.region.")).length, 6);
  assert.equal(firstPage.primitives.find(value => value.id === "regions.list.next").enabled, true);
  state.regionPage = 1;
  const secondPage = regionUiV2PackForPlayer(base, "owner", many, known.all(), state)
    .windows.find(value => value.id === "server.regions");
  assert.equal(secondPage.primitives.filter(value => value.id.startsWith("list.region.")).length, 1);
  console.log("Region UI v2 navigation, modal authorization, search and membership: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
