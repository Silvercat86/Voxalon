const assert = require("node:assert/strict");
const { CentralAccountProjection } = require("../dist/central-account-projection");

(async () => {
  let calls = 0;
  let fail = false;
  const projection = new CentralAccountProjection({
    async getGameServerAccountSnapshot(accountId) {
      calls += 1;
      if (fail) throw new Error("control plane unavailable");
      return { revision: String(calls), updatedAt: "2026-09-22T00:00:00.000Z", balances: [{ currencyCode: "TEST", balance: "10" }], entitlements: ["test_badge"] };
    },
  }, { cacheTtlMs: 60_000 });
  const first = await projection.resolve("11111111-1111-4111-8111-111111111111");
  assert.equal(first.revision, "1");
  assert.equal((await projection.resolve("11111111-1111-4111-8111-111111111111")).revision, "1");
  assert.equal(calls, 1, "unexpired snapshots are reused");
  assert.equal((await projection.resolve("11111111-1111-4111-8111-111111111111", true)).revision, "2");
  fail = true;
  assert.equal(await projection.resolve("11111111-1111-4111-8111-111111111111", true), undefined,
    "a failed refresh must not serve stale account benefits");
  const bounded = new CentralAccountProjection({
    async getGameServerAccountSnapshot(accountId) {
      return { revision: accountId, updatedAt: "2026-01-01T00:00:00.000Z", balances: [], entitlements: [] };
    },
  }, { cacheTtlMs: 30_000, maxEntries: 1 });
  await bounded.resolve("first");
  await bounded.resolve("second");
  assert.equal((await bounded.resolve("first")).revision, "first", "an evicted entry is loaded again safely");
  console.log("Central account projection cache contract passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
