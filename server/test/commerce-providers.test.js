const assert = require("node:assert/strict");
const { createHmac } = require("node:crypto");
const { createFakeCommerceProof, FakeCommerceProvider, InvalidProviderProofError, YandexGamesCommerceProvider } = require("../dist/control-plane/commerce-providers");

function yandexProof(secret, data, issuedAt = Math.floor(Date.now() / 1000)) {
  const message = Buffer.from(JSON.stringify({ algorithm: "HMAC-SHA256", issuedAt, data }));
  return `${createHmac("sha256", secret).update(message).digest("base64")}.${message.toString("base64")}`;
}

(async () => {
  const secret = "test-commerce-secret-with-at-least-32-characters";
  const provider = new FakeCommerceProvider(secret);
  const payload = {
    transactionId: "transaction-1",
    productId: "rubies_100",
    developerPayload: "vci1_123456789012345678901234",
    purchasedAt: "2026-09-21T00:00:00.000Z",
  };
  const proof = createFakeCommerceProof(secret, payload);
  const verified = await provider.verify(proof);
  assert.equal(verified.provider, "fake");
  assert.equal(verified.transactionId, payload.transactionId);
  assert.equal(verified.providerProductId, payload.productId);
  assert.equal(verified.developerPayload, payload.developerPayload);
  assert.equal(verified.evidence, proof);
  await assert.rejects(provider.verify(`${proof.slice(0, -1)}x`), InvalidProviderProofError);
  await assert.rejects(provider.verify("not-a-proof"), InvalidProviderProofError);
  const yandexSecret = "yandex-test-secret-with-enough-entropy";
  const yandex = new YandexGamesCommerceProvider(yandexSecret, 900);
  const purchase = { token: "purchase-token-1", product: { id: "rubies_100" }, developerPayload: payload.developerPayload };
  const signed = yandexProof(yandexSecret, purchase);
  const yandexVerified = await yandex.verify(signed);
  assert.equal(yandexVerified.provider, "yandex-games");
  assert.equal(yandexVerified.transactionId, "purchase-token-1");
  assert.equal(yandexVerified.providerProductId, "rubies_100");
  assert.equal((await yandex.verifyMany(yandexProof(yandexSecret, [purchase, { ...purchase, token: "purchase-token-2" }]))).length, 2);
  await assert.rejects(yandex.verify(`${signed.slice(0, -1)}A`), InvalidProviderProofError);
  await assert.rejects(yandex.verify(yandexProof("wrong-yandex-secret-with-enough-entropy", purchase)), InvalidProviderProofError);
  await assert.rejects(yandex.verify(yandexProof(yandexSecret, purchase, Math.floor(Date.now() / 1000) - 901)), InvalidProviderProofError);
  await assert.rejects(yandex.verify(yandexProof(yandexSecret, [purchase])), InvalidProviderProofError);
  console.log("Commerce provider proof contract passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
