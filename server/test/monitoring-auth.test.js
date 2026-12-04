const assert = require("node:assert/strict");
const { createHash } = require("node:crypto");
const {
  authenticateMonitoringRequest,
  isLoopbackAddress,
  parseMonitoringTokenHashes,
} = require("../dist/monitoring-auth");

const ownerToken = "owner-monitoring-token-with-more-than-32-characters";
const codexToken = "codex-monitoring-token-with-more-than-32-characters";
const sha256 = value => createHash("sha256").update(value).digest("hex");
const configured = parseMonitoringTokenHashes(`owner:${sha256(ownerToken)},codex:${sha256(codexToken)}`);

assert.deepEqual(configured.map(entry => entry.label), ["owner", "codex"]);
assert.equal(authenticateMonitoringRequest(`Bearer ${ownerToken}`, configured), "owner");
assert.equal(authenticateMonitoringRequest(`Bearer ${codexToken}`, configured), "codex");
assert.equal(authenticateMonitoringRequest(`Bearer ${ownerToken}x`, configured), undefined);
assert.equal(authenticateMonitoringRequest(ownerToken, configured), undefined);
assert.equal(authenticateMonitoringRequest("Bearer short", configured), undefined);
assert.equal(authenticateMonitoringRequest(undefined, configured), undefined);
assert.equal(isLoopbackAddress("::ffff:127.0.0.1"), true);
assert.equal(isLoopbackAddress("127.10.20.30"), true);
assert.equal(isLoopbackAddress("10.0.0.1"), false);
assert.throws(() => parseMonitoringTokenHashes("owner:not-a-hash"), /label:sha256/);
assert.throws(() => parseMonitoringTokenHashes(`owner:${sha256(ownerToken)},owner:${sha256(codexToken)}`), /duplicate label/);

console.log("Monitoring token authentication: OK");
