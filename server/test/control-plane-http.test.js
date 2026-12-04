const assert = require("node:assert/strict");
const { once } = require("node:events");
const { createControlPlaneHttpServer } = require("../dist/control-plane/http-server");
const { InvalidRefreshCredentialError, ProviderIdentityConflictError } = require("../dist/control-plane/accounts");
const { InvalidProviderProofError } = require("../dist/control-plane/commerce-providers");
const { ServerUnavailableError } = require("../dist/control-plane/registry");

async function listen(server) {
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return server.address().port;
}

(async () => {
  let readiness = { ready: true, reason: "ready", expectedMigrationVersion: 1, migrationVersion: 1 };
  let probes = 0;
  let revoked = false;
  const accountApi = {
    async createGuest() { return { accountId: "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80", credential: "vc1_12345678901234567890123456789012", expiresAt: 1_800_000_000 }; },
    async migrateLegacyAccount(accountId) { return { accountId, credential: "vc1_legacy1234567890123456789012345", expiresAt: 1_800_000_000 }; },
    async authenticateRefreshCredential(credential) {
      if (credential !== "vc1_12345678901234567890123456789012") throw new InvalidRefreshCredentialError();
      return { accountId: "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80", expiresAt: 1_800_000_000 };
    },
    async revokeRefreshCredential(credential) {
      if (credential !== "vc1_12345678901234567890123456789012") throw new InvalidRefreshCredentialError();
      revoked = true;
    },
    async rotateRefreshCredential(credential) {
      if (credential !== "vc1_12345678901234567890123456789012") throw new InvalidRefreshCredentialError();
      return { accountId: "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80", credential: "vc1_rotated123456789012345678901234", expiresAt: 1_800_000_000 };
    },
  };
  const registryApi = {
    async listCompatibleServers(version) {
      return version === "0.1.0" ? [{ id: "survival-a", name: "Survival A", description: "fixture", modeId: "survival", worldId: "11111111-1111-4111-8111-111111111111", webSocketUrl: "wss://survival.invalid/ws", protocolVersion: 1, clientVersion: version }] : [];
    },
    async resolveCompatibleServer(serverId, version) {
      if (serverId !== "survival-a" || version !== "0.1.0") throw new ServerUnavailableError();
      return { id: serverId, name: "Survival A", description: "fixture", modeId: "survival", worldId: "11111111-1111-4111-8111-111111111111", webSocketUrl: "wss://survival.invalid/ws", protocolVersion: 1, clientVersion: version };
    },
  };
  const server = createControlPlaneHttpServer(async () => {
    probes += 1;
    return readiness;
  }, { commit: "test-commit", builtAt: "2026-09-20T00:00:00Z" }, {
    token: "test-service-token", accounts: accountApi, registry: registryApi,
    identityLinks: { async link(accountId, provider, proof) {
      if (proof === "bad") throw new InvalidProviderProofError();
      if (proof === "claimed") throw new ProviderIdentityConflictError();
      assert.equal(accountId, "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80");
      return { provider, linked: true };
    } },
  });
  const port = await listen(server);

  try {
    const health = await fetch(`http://127.0.0.1:${port}/healthz`);
    assert.equal(health.status, 200);
    assert.equal(probes, 0, "liveness must not depend on PostgreSQL");

    const ready = await fetch(`http://127.0.0.1:${port}/readyz`);
    assert.equal(ready.status, 200);
    assert.equal((await ready.json()).database.migrationVersion, 1);

    readiness = { ready: false, reason: "schema_outdated", expectedMigrationVersion: 1, migrationVersion: 0 };
    const stale = await fetch(`http://127.0.0.1:${port}/readyz`);
    assert.equal(stale.status, 503);
    assert.equal((await stale.json()).database.reason, "schema_outdated");

    const version = await fetch(`http://127.0.0.1:${port}/versionz`);
    assert.equal(version.status, 503);
    const versionBody = await version.json();
    assert.equal(versionBody.build.commit, "test-commit");
    assert.equal(versionBody.database.expectedMigrationVersion, 1);

    const catalog = await fetch(`http://127.0.0.1:${port}/v1/servers?clientVersion=0.1.0`);
    assert.equal(catalog.status, 200);
    assert.equal((await catalog.json()).servers[0].id, "survival-a");
    assert.equal((await fetch(`http://127.0.0.1:${port}/v1/servers`)).status, 400);

    const internalBase = `http://127.0.0.1:${port}/internal/v1/accounts`;
    assert.equal((await fetch(`${internalBase}/guest`, { method: "POST" })).status, 401);
    const guest = await fetch(`${internalBase}/guest`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" }, body: "{}",
    });
    assert.equal(guest.status, 201);
    assert.match((await guest.json()).credential, /^vc1_/);
    const playerIdAttempt = await fetch(`${internalBase}/refresh`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" },
      body: JSON.stringify({ credential: "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80" }),
    });
    assert.equal(playerIdAttempt.status, 401, "a public player ID is never a refresh credential");
    const rotation = await fetch(`${internalBase}/credentials/rotate`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" },
      body: JSON.stringify({ credential: "vc1_12345678901234567890123456789012" }),
    });
    assert.equal(rotation.status, 200);
    const revoke = await fetch(`${internalBase}/credentials/revoke`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" },
      body: JSON.stringify({ credential: "vc1_12345678901234567890123456789012" }),
    });
    assert.equal(revoke.status, 204); assert.equal(revoked, true);
    const linkInput = { accountId: "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80", provider: "yandex-games", proof: "signed" };
    assert.equal((await postJson(port, "/internal/v1/accounts/providers/link", "", linkInput)).status, 401);
    const linked = await postJson(port, "/internal/v1/accounts/providers/link", "test-service-token", linkInput);
    assert.equal(linked.status, 200);
    assert.deepEqual(await linked.json(), { provider: "yandex-games", linked: true });
    assert.equal((await postJson(port, "/internal/v1/accounts/providers/link", "test-service-token", { ...linkInput, proof: "bad" })).status, 400);
    assert.equal((await postJson(port, "/internal/v1/accounts/providers/link", "test-service-token", { ...linkInput, proof: "claimed" })).status, 409);
    const resolved = await fetch(`${internalBase.replace("/accounts", "/registry")}/resolve`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" },
      body: JSON.stringify({ serverId: "survival-a", clientVersion: "0.1.0" }),
    });
    assert.equal(resolved.status, 200); assert.equal((await resolved.json()).webSocketUrl, "wss://survival.invalid/ws");
    const disabled = await fetch(`${internalBase.replace("/accounts", "/registry")}/resolve`, {
      method: "POST", headers: { authorization: "Bearer test-service-token", "content-type": "application/json" },
      body: JSON.stringify({ serverId: "disabled", clientVersion: "0.1.0" }),
    });
    assert.equal(disabled.status, 404);

    const acceptedBatches = [];
    const analyticsServer = createControlPlaneHttpServer(async () => readiness, { commit: "test-commit", builtAt: "2026-09-20T00:00:00Z" }, {
      authorizer: { async authenticate(token) { return token === "game-token" ? { serviceId: "game-test", serverId: "survival-a", role: "game-server" } : undefined; } },
      analytics: { async ingest(principal, events) { acceptedBatches.push({ principal, events }); return { accepted: events.length, duplicate: 0 }; } },
    });
    const analyticsPort = await listen(analyticsServer);
    const largeBatch = Array.from({ length: 100 }, (_, index) => ({
      eventId: `00000000-0000-4000-8000-${String(index).padStart(12, "0")}`,
      type: "session_join", playerId: "11111111-1111-4111-8111-111111111111",
      connectionId: `22222222-2222-4222-8222-${String(index).padStart(12, "0")}`,
      occurredAt: "2026-09-20T00:00:00.000Z", payload: { detail: "x".repeat(96), detail2: "x".repeat(96), detail3: "x".repeat(96) },
    }));
    const analyticsResponse = await fetch(`http://127.0.0.1:${analyticsPort}/internal/v1/analytics/events`, {
      method: "POST", headers: { authorization: "Bearer game-token", "content-type": "application/json" }, body: JSON.stringify({ events: largeBatch }),
    });
    assert.equal(analyticsResponse.status, 202, "a full bounded analytics batch must fit the internal request cap");
    assert.equal(acceptedBatches[0].events.length, 100);
    const customAnalytics = await postJson(analyticsPort, "/internal/v1/analytics/events", "game-token",
      { events: [{ ...largeBatch[0], eventId: "ffffffff-ffff-4fff-8fff-ffffffffffff",
        type: "friend_invite_accepted" }] });
    assert.equal(customAnalytics.status, 202, "new gameplay events should not require a Control Plane code change");
    assert.equal(acceptedBatches[1].events[0].type, "friend_invite_accepted");
    analyticsServer.close(); await once(analyticsServer, "close");

    const clientBatches = [];
    const clientAnalyticsServer = createControlPlaneHttpServer(async () => readiness,
      { commit: "test-commit", builtAt: "2026-09-20T00:00:00Z" }, {
        token: "identity-token",
        clientAnalytics: { async ingest(events) {
          clientBatches.push(events); return { accepted: events.length, duplicate: 0 };
        } },
      });
    const clientAnalyticsPort = await listen(clientAnalyticsServer);
    const archived = { schemaVersion: 2, source: "client",
      eventId: "11111111-1111-4111-8111-111111111111", installation: "a".repeat(64),
      launchId: "22222222-2222-4222-8222-222222222222",
      attemptId: "33333333-3333-4333-8333-333333333333",
      name: "play_clicked", occurredAt: "2026-09-20T00:00:00.000Z",
      receivedAt: "2026-09-20T00:00:01.000Z" };
    assert.equal((await postJson(clientAnalyticsPort, "/internal/v1/analytics/client-events", "",
      { events: [archived] })).status, 401);
    assert.equal((await postJson(clientAnalyticsPort, "/internal/v1/analytics/client-events", "identity-token",
      { events: [{ ...archived, accountId: archived.eventId }] })).status, 400,
      "client events cannot claim a trusted account ID");
    assert.equal((await postJson(clientAnalyticsPort, "/internal/v1/analytics/client-events", "identity-token",
      { events: [archived] })).status, 202);
    assert.equal(clientBatches[0][0].attemptId, archived.attemptId);
    clientAnalyticsServer.close(); await once(clientAnalyticsServer, "close");

    const commerceCalls = [];
    const commerceServer = createControlPlaneHttpServer(async () => readiness, { commit: "test-commit", builtAt: "2026-09-20T00:00:00Z" }, {
      authorizer: { async authenticate(token) {
        if (token === "identity-token") return { serviceId: "identity-test", role: "identity-service" };
        if (token === "game-token") return { serviceId: "game-test", serverId: "survival-a", role: "game-server" };
        return undefined;
      } },
      commerce: {
        async listCatalog(serverId, provider) {
          commerceCalls.push(["catalog", serverId, provider]);
          return [{ productId: "test_badge", displayName: "Test badge", description: "Test",
            productType: "entitlement", providerProductId: "badge_1" }];
        },
        async createIntent(accountId, provider, providerProductId) {
          commerceCalls.push(["intent", accountId, provider, providerProductId]);
          return { intentId: "33333333-3333-4333-8333-333333333333", provider, providerProductId, developerPayload: "vci1_123456789012345678901234", expiresAt: "2026-09-20T01:00:00.000Z" };
        },
        async confirmPurchase(accountId, provider, proof) {
          commerceCalls.push(["confirm", accountId, provider, proof]);
          return { purchaseId: "44444444-4444-4444-8444-444444444444", provider, providerTransactionId: "transaction-1", providerProductId: "rubies_100", productId: "rubies.100", status: "granted", duplicate: false, consumable: true };
        },
        async recoverPurchases(accountId, provider, proof) {
          commerceCalls.push(["recover", accountId, provider, proof]);
          return { purchases: [], rejected: 0 };
        },
        async getState(accountId) { commerceCalls.push(["state", accountId]); return { balances: [{ currencyCode: "RUBY", balance: "100" }], entitlements: [] }; },
        async getStateForServer(accountId, serverId) {
          commerceCalls.push(["snapshot", accountId, serverId]);
          return { revision: "4", updatedAt: "2026-09-22T00:00:00.000Z", balances: [{ currencyCode: "RUBY", balance: "100" }], entitlements: ["no_ads"] };
        },
        async hasEntitlement(accountId, code, serverId) { commerceCalls.push(["entitlement", accountId, code, serverId]); return true; },
      },
    });
    const commercePort = await listen(commerceServer);
    const commerceAccount = "11111111-1111-4111-8111-111111111111";
    const commerceCatalog = await postJson(commercePort, "/internal/v1/commerce/catalog", "game-token", { provider: "fake" });
    assert.equal(commerceCatalog.status, 200);
    assert.deepEqual(await commerceCatalog.json(),
      { products: [{ productId: "test_badge", displayName: "Test badge", description: "Test", productType: "entitlement", providerProductId: "badge_1" }] });
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/intents", "identity-token", { accountId: commerceAccount, provider: "fake", providerProductId: "rubies_100" })).status, 201);
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/purchases/confirm", "identity-token", { accountId: commerceAccount, provider: "fake", proof: "proof" })).status, 200);
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/purchases/recover", "identity-token", { accountId: commerceAccount, provider: "fake", proof: "proof" })).status, 200);
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/state", "identity-token", { accountId: commerceAccount })).status, 200);
    const snapshot = await postJson(commercePort, "/internal/v1/commerce/account-snapshot", "game-token", { accountId: commerceAccount });
    assert.equal(snapshot.status, 200);
    assert.deepEqual(await snapshot.json(), { revision: "4", updatedAt: "2026-09-22T00:00:00.000Z", balances: [{ currencyCode: "RUBY", balance: "100" }], entitlements: ["no_ads"] });
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/account-snapshot", "identity-token", { accountId: commerceAccount })).status, 401);
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/entitlements/check", "identity-token", { accountId: commerceAccount, entitlementCode: "no_ads" })).status, 401);
    assert.equal((await postJson(commercePort, "/internal/v1/commerce/entitlements/check", "game-token", { accountId: commerceAccount, entitlementCode: "no_ads" })).status, 200);
    assert.equal(commerceCalls.length, 7);
    commerceServer.close(); await once(commerceServer, "close");

    assert.equal((await fetch(`http://127.0.0.1:${port}/unknown`)).status, 404);
  } finally {
    server.close();
    await once(server, "close");
  }

  console.log("Control-plane HTTP health contract passed");
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});

async function postJson(port, route, token, input) {
  return fetch(`http://127.0.0.1:${port}${route}`, {
    method: "POST", headers: { authorization: `Bearer ${token}`, "content-type": "application/json" }, body: JSON.stringify(input),
  });
}
