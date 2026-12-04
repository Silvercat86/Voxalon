const assert = require("node:assert/strict");
const { mkdtempSync, readFileSync, rmSync, writeFileSync } = require("node:fs");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { ClaimStore, claimRadius, claimsOverlap, containsClaimPosition } = require("../dist/claim-store");

const directory = mkdtempSync(join(tmpdir(), "claim-store-"));
const path = join(directory, "claims.json");
const gold = { center: { x: 100, y: 60, z: 100 }, tier: "gold", ownerId: "owner", memberIds: [] };
const diamond = { center: { x: 120, y: 60, z: 100 }, tier: "diamond", ownerId: "other", memberIds: [] };
try {
  assert.equal(claimRadius("gold"), 4);
  assert.equal(claimRadius("diamond"), 7);
  assert.equal(claimRadius("netherite"), 10);
  assert.equal(containsClaimPosition(gold, { x: 104, y: 64, z: 96 }), true, "The 9-block cube includes each upper edge");
  assert.equal(containsClaimPosition(gold, { x: 96, y: 56, z: 104 }), true, "The 9-block cube includes each lower edge");
  assert.equal(containsClaimPosition(gold, { x: 105, y: 60, z: 100 }), false);
  assert.equal(containsClaimPosition(gold, { x: 100, y: 65, z: 100 }), false, "Protection ends above the cube");
  assert.equal(containsClaimPosition(gold, { x: 100, y: 55, z: 100 }), false, "Protection ends below the cube");
  assert.equal(claimsOverlap(gold, { ...diamond, center: { x: 111, y: 60, z: 100 } }), true);
  assert.equal(claimsOverlap(gold, { ...diamond, center: { x: 112, y: 60, z: 100 } }), false);
  assert.equal(claimsOverlap(gold, { ...diamond, center: { x: 100, y: 71, z: 100 } }), true);
  assert.equal(claimsOverlap(gold, { ...diamond, center: { x: 100, y: 72, z: 100 } }), false);

  const store = new ClaimStore(path);
  assert.equal(store.create(gold), "created");
  assert.equal(store.create({ ...diamond, center: { x: 111, y: 60, z: 100 } }), "overlap");
  assert.equal(store.create(diamond), "created");
  const stacked = { ...diamond, ownerId: "stacked-owner", center: { x: 100, y: 75, z: 100 } };
  assert.equal(store.create(stacked), "created", "Vertically separate cubes may share horizontal coordinates");
  assert.equal(store.canUse("intruder", { x: 100, y: 52, z: 100 }), true);
  assert.equal(store.canUse("intruder", stacked.center), false);
  assert.equal(store.canUse("intruder", { x: 100, y: 60, z: 100 }), false);
  assert.equal(store.canUse("intruder", { x: 109, y: 60, z: 100 }), true);
  assert.equal(store.canUse("owner", gold.center), true);
  assert.equal(store.addMember("intruder", gold.center, "friend"), false);
  assert.equal(store.addMember("owner", gold.center, "friend"), true);
  assert.equal(store.canUse("friend", gold.center), true);
  assert.equal(store.canBreakCore("friend", gold.center), false);
  assert.equal(store.canBreakCore("owner", gold.center), true);
  assert.equal(store.remove("friend", gold.center), false);
  assert.equal(store.removeMember("owner", gold.center, "friend"), true);
  assert.equal(store.canUse("friend", gold.center), false);

  const publicClaim = store.at(gold.center);
  publicClaim.memberIds.push("intruder");
  publicClaim.center.x = 0;
  assert.equal(store.canUse("intruder", gold.center), false);
  assert.equal(store.atCore(gold.center).ownerId, "owner");

  const restored = new ClaimStore(path);
  assert.equal(restored.all().length, 3);
  assert.equal(restored.canUse("intruder", stacked.center), false, "Stacked claim survives restart");
  assert.equal(restored.canUse("intruder", gold.center), false);
  assert.equal(restored.remove("owner", gold.center), true);
  assert.equal(restored.canUse("intruder", gold.center), true);
  assert.equal(JSON.parse(readFileSync(path, "utf8")).claims.length, 2);

  assert.equal(restored.create(gold, 1000), "created", "Manual removal must not impose a raid cooldown");
  assert.equal(restored.destroyByExplosion(gold.center, 2000, 1200000), true);
  assert.equal(restored.create(gold, 3000), "raid_cooldown");
  assert.equal(new ClaimStore(path).create(gold, 3000), "raid_cooldown", "Raid cooldown must survive a restart");
  assert.equal(restored.create(gold, 1202000), "created", "Claim should be placeable after cooldown expires");

  const raided = { center: { x: 300, y: 60, z: 300 }, tier: "gold", ownerId: "raider-target", memberIds: [] };
  assert.equal(restored.create(raided, 2_000_000), "created");
  for (let attack = 1; attack <= 4; attack++) {
    const hit = restored.damageCore(raided.center, "attacker", 25, 2_000_000 + attack, 300_000, 3_600_000);
    assert.equal(hit.rejected, false);
    assert.equal(hit.claim.coreHp, 100 - attack * 25);
    assert.equal(hit.breached, attack === 4);
  }
  assert.equal(restored.atCore(raided.center).ownerId, "raider-target", "A breach does not remove the claim");
  assert.equal(restored.canUse("attacker", raided.center, 2_100_000), true, "Raiders may build-break during breach");
  assert.equal(new ClaimStore(path).atCore(raided.center).coreHp, 0, "Core HP and breach state survive restart");
  const ended = restored.tickRaid(2_300_005, 600_000);
  assert.equal(ended.some(event => event.kind === "breach_ended"), true);
  assert.equal(restored.canUse("attacker", raided.center, 2_300_006), false, "Protection returns when breach expires");
  assert.equal(restored.damageCore(raided.center, "attacker", 25, 2_300_006, 300_000, 3_600_000).rejected, true,
    "Anti-raid blocks a fresh Core attack");

  const recovering = { center: { x: 400, y: 60, z: 400 }, tier: "gold", ownerId: "recovering", memberIds: [] };
  assert.equal(restored.create(recovering, 2_400_000), "created");
  assert.equal(restored.damageCore(recovering.center, "attacker", 25, 2_400_001, 300_000, 3_600_000).claim.coreHp, 75);
  assert.equal(restored.tickRaid(3_000_001, 600_000).some(event => event.kind === "core_recovered"), true);
  assert.equal(restored.atCore(recovering.center).coreHp, 100);

  const limitPath = join(directory, "owner-limit.json");
  const limited = new ClaimStore(limitPath);
  const firstOwned = { center: { x: 500, y: 60, z: 500 }, tier: "gold", ownerId: "limited-owner", memberIds: [] };
  const secondOwned = { ...firstOwned, center: { x: 530, y: 60, z: 500 } };
  assert.equal(limited.create(firstOwned), "created");
  assert.equal(limited.create(secondOwned), "owner_limit", "a second active region is rejected");
  assert.equal(limited.addMember("limited-owner", firstOwned.center, "member"), true);
  assert.equal(limited.create({ ...secondOwned, ownerId: "member" }), "created", "membership does not consume ownership quota");
  const limitedReloaded = new ClaimStore(limitPath);
  assert.equal(limitedReloaded.create({ ...secondOwned, center: { x: 560, y: 60, z: 500 } }), "owner_limit",
    "owner quota survives restart");
  assert.equal(limitedReloaded.remove("limited-owner", firstOwned.center), true);
  assert.equal(limitedReloaded.create({ ...secondOwned, center: { x: 560, y: 60, z: 500 } }), "created",
    "owner can replace a removed Core");

  writeFileSync(path, JSON.stringify({ version: 1, claims: [gold, gold] }));
  assert.throws(() => new ClaimStore(path), /Overlapping claims/);
  writeFileSync(path, JSON.stringify({ version: 1, claims: [{ ...gold, memberIds: ["owner"] }] }));
  assert.throws(() => new ClaimStore(path), /Invalid claim store/);
  console.log("Claim geometry, ownership and persistence: OK");
} finally {
  rmSync(directory, { recursive: true, force: true });
}
