const assert = require("node:assert/strict");
const { persistOwnershipHandoff } = require("../dist/ownership-handoff");

(async () => {
  const successful = { handoffFrozen: false };
  let observedFrozen = false;
  const success = await persistOwnershipHandoff(successful, async () => {
    observedFrozen = successful.handoffFrozen;
  });
  assert.deepEqual(success, { ok: true });
  assert.equal(observedFrozen, true, "old owner was mutable during strict persistence");
  assert.equal(successful.handoffFrozen, true, "successful owner was unfrozen before takeover commit");

  const failed = { handoffFrozen: false };
  const injected = new Error("injected handoff persistence failure");
  const failure = await persistOwnershipHandoff(failed, async () => { throw injected; });
  assert.equal(failure.ok, false);
  assert.equal(failure.error, injected);
  assert.equal(failed.handoffFrozen, false, "failed handoff did not restore old ownership");

  console.log("Strict duplicate-login persistence boundary: OK");
})().catch(error => { console.error(error); process.exitCode = 1; });
