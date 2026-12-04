const assert = require("node:assert/strict");
const { createHmac } = require("node:crypto");
const { YandexGamesIdentityProvider, IdentityLinkService } = require("../dist/control-plane/identity-providers");
const { InvalidProviderProofError } = require("../dist/control-plane/commerce-providers");

function signed(secret, data) {
  const message = Buffer.from(JSON.stringify({ algorithm: "HMAC-SHA256", issuedAt: Math.floor(Date.now() / 1000), data }));
  return `${createHmac("sha256", secret).update(message).digest("base64")}.${message.toString("base64")}`;
}

(async () => {
  const secret = "yandex-test-secret-with-enough-entropy";
  const provider = new YandexGamesIdentityProvider(secret);
  assert.equal(await provider.verifySubject(signed(secret, { uniqueID: "verified-player" })), "verified-player");
  await assert.rejects(provider.verifySubject(signed(secret, { name: "unverified" })), InvalidProviderProofError);
  await assert.rejects(provider.verifySubject(signed("wrong-secret-with-enough-entropy", { uniqueID: "verified-player" })), InvalidProviderProofError);
  const calls = [];
  const service = new IdentityLinkService({ async linkProviderIdentity(...args) { calls.push(args); return { provider: args[1], linked: true }; } }, [provider]);
  assert.deepEqual(await service.link("11111111-1111-4111-8111-111111111111", "yandex-games", signed(secret, { uniqueID: "verified-player" })), { provider: "yandex-games", linked: true });
  assert.deepEqual(calls[0], ["11111111-1111-4111-8111-111111111111", "yandex-games", "verified-player"]);
  await assert.rejects(service.link("11111111-1111-4111-8111-111111111111", "unknown", signed(secret, { uniqueID: "verified-player" })), InvalidProviderProofError);
  console.log("Yandex identity proof contract passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
