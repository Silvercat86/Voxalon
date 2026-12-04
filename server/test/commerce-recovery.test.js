const assert = require("node:assert/strict");
const { CommerceService, CommerceConflictError, CommerceInvalidRequestError } = require("../dist/control-plane/commerce");

(async () => {
  const calls = [];
  const adapter = { provider: "yandex-games", async verifyMany() {
    return [
      { provider: "yandex-games", transactionId: "paid-1" },
      { provider: "yandex-games", transactionId: "unmatched" },
      { provider: "yandex-games", transactionId: "belongs-to-another-account" },
      { provider: "yandex-games", transactionId: "paid-2" },
    ];
  } };
  const store = { async confirmVerifiedPurchase(accountId, purchase, fault, graceSeconds) {
    calls.push([accountId, purchase.transactionId, graceSeconds]);
    if (purchase.transactionId === "unmatched") throw new CommerceInvalidRequestError("No account-bound intent");
    if (purchase.transactionId === "belongs-to-another-account") throw new CommerceConflictError("Already bound");
    return { providerTransactionId: purchase.transactionId, status: "granted", duplicate: false, consumable: true };
  } };
  const service = new CommerceService(store, [adapter], 3600);
  const result = await service.recoverPurchases("11111111-1111-4111-8111-111111111111", "yandex-games", "signed-proof");
  assert.equal(result.rejected, 2);
  assert.deepEqual(result.purchases.map(p => p.providerTransactionId), ["paid-1", "paid-2"]);
  assert.equal(calls.length, 4);
  assert.ok(calls.every(call => call[2] === 3600));
  await assert.rejects(service.recoverPurchases("id", "missing", "proof"), CommerceInvalidRequestError);
  console.log("Commerce recovery account-bound retry contract passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
