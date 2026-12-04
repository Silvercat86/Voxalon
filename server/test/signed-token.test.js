const assert = require("node:assert/strict");
const { generateKeyPairSync } = require("node:crypto");
const { issueSignedToken, verifySignedToken } = require("../dist/signed-token");

const keys = generateKeyPairSync("ed25519", {
  privateKeyEncoding: { type: "pkcs8", format: "pem" },
  publicKeyEncoding: { type: "spki", format: "pem" },
});
const other = generateKeyPairSync("ed25519", {
  privateKeyEncoding: { type: "pkcs8", format: "pem" },
  publicKeyEncoding: { type: "spki", format: "pem" },
});
const now = 2_000_000_000;
const token = issueSignedToken({
  iss: "voxalon-identity", aud: "voxalon-game", sub: "player-1234", typ: "session",
  serverId: "survival-1", clusterId: "eu-an", iat: now - 1, exp: now + 120,
}, keys.privateKey, "test-1");

const claims = verifySignedToken(token, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", serverId: "survival-1", clusterId: "eu-an", now,
});
assert.equal(claims.sub, "player-1234");
assert.equal(claims.serverId, "survival-1");
assert.equal(claims.clusterId, "eu-an");
const linkedToken = issueSignedToken({
  iss: "voxalon-identity", aud: "voxalon-game", sub: "player-1234", typ: "session",
  serverId: "survival-1", clusterId: "eu-an", iat: now - 1, exp: now + 120,
  launchId: "11111111-1111-4111-8111-111111111111",
  attemptId: "22222222-2222-4222-8222-222222222222", installation: "a".repeat(64),
}, keys.privateKey, "test-1");
assert.equal(verifySignedToken(linkedToken, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", now,
}).attemptId, "22222222-2222-4222-8222-222222222222");
const malformedLinkedToken = issueSignedToken({
  iss: "voxalon-identity", aud: "voxalon-game", sub: "player-1234", typ: "session",
  iat: now - 1, exp: now + 120, attemptId: "invalid",
}, keys.privateKey, "test-1");
assert.throws(() => verifySignedToken(malformedLinkedToken, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", now,
}), /analytics identity/);
assert.throws(() => verifySignedToken(token, other.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", serverId: "survival-1", clusterId: "eu-an", now,
}), /signature/);
assert.throws(() => verifySignedToken(token, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", serverId: "anarchy-1", clusterId: "eu-an", now,
}), /another server/);
assert.throws(() => verifySignedToken(token, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", serverId: "survival-1", clusterId: "ru-an", now,
}), /another cluster/);
assert.throws(() => verifySignedToken(token, keys.publicKey, {
  issuer: "voxalon-identity", audience: "voxalon-game", type: "session", serverId: "survival-1", clusterId: "eu-an", now: now + 121,
}), /expired/);

console.log("Signed Voxalon identity tokens: OK");
