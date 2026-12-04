const assert = require("node:assert/strict");
const { execFileSync, spawn } = require("node:child_process");
const { createHmac, generateKeyPairSync, randomBytes, randomUUID } = require("node:crypto");
const { mkdtemp, rm, writeFile } = require("node:fs/promises");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const { CONTROL_PLANE_SCHEMA_VERSION } = require("../dist/control-plane/readiness");
const composeFile = path.join(root, "compose.control-plane.yaml");
const project = `voxalon-cp-test-${process.pid}-${Date.now()}`.toLowerCase();
const accountsOnly = process.argv.includes("--accounts-only");

function docker(args, options = {}) {
  const stdio = options.capture
    ? [options.input ? "pipe" : "ignore", "pipe", "pipe"]
    : options.input
      ? ["pipe", "inherit", "inherit"]
      : "inherit";
  return execFileSync("docker", args, {
    cwd: root,
    env: testEnvironment,
    maxBuffer: 20 * 1024 * 1024,
    stdio,
    ...(options.input ? { input: options.input } : {}),
  });
}

function compose(args, options) {
  return docker(["compose", "-p", project, "-f", composeFile, ...args], options);
}

function reservePort() {
  return new Promise((resolve, reject) => {
    const server = net.createServer();
    server.once("error", reject);
    server.listen(0, "127.0.0.1", () => {
      const address = server.address();
      const port = typeof address === "object" && address ? address.port : 0;
      server.close(error => error ? reject(error) : resolve(port));
    });
  });
}

async function waitForStatus(port, expectedStatus, expectedReason, timeoutMs = 90_000) {
  const deadline = Date.now() + timeoutMs;
  let last = "no response";
  while (Date.now() < deadline) {
    try {
      const response = await fetch(`http://127.0.0.1:${port}/readyz`);
      const body = await response.json();
      last = `${response.status} ${JSON.stringify(body)}`;
      if (response.status === expectedStatus && (!expectedReason || body.database?.reason === expectedReason)) return body;
    } catch (error) {
      last = error instanceof Error ? error.message : String(error);
    }
    await new Promise(resolve => setTimeout(resolve, 500));
  }
  throw new Error(`Timed out waiting for readiness ${expectedStatus}/${expectedReason ?? "any"}: ${last}`);
}

async function post(port, route, token, input) {
  let lastError;
  for (let attempt = 0; attempt < 3; attempt += 1) {
    try {
      const response = await fetch(`http://127.0.0.1:${port}${route}`, {
        method: "POST", headers: { authorization: `Bearer ${token}`, "content-type": "application/json", connection: "close" }, body: JSON.stringify(input),
      });
      return { status: response.status, body: response.status === 204 ? {} : await response.json() };
    } catch (error) {
      lastError = error;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
  }
  throw lastError;
}

async function waitForIdentity(port) {
  const deadline = Date.now() + 10_000;
  while (Date.now() < deadline) {
    try { if ((await fetch(`http://127.0.0.1:${port}/readyz`)).ok) return; } catch { /* Starting. */ }
    await new Promise(resolve => setTimeout(resolve, 50));
  }
  throw new Error("Identity bridge did not start");
}

function stop(child) {
  if (!child || child.exitCode !== null) return Promise.resolve();
  return new Promise(resolve => { child.once("exit", resolve); child.kill("SIGTERM"); });
}

const migrationPassword = randomBytes(24).toString("hex");
const applicationPassword = randomBytes(24).toString("hex");
const internalToken = randomBytes(32).toString("base64url");
const fakeCommerceSecret = randomBytes(32).toString("base64url");
const yandexCommerceSecret = randomBytes(32).toString("base64url");
function yandexProof(data, secret = yandexCommerceSecret) {
  const message = Buffer.from(JSON.stringify({ algorithm: "HMAC-SHA256", issuedAt: Math.floor(Date.now() / 1000), data }));
  return `${createHmac("sha256", secret).update(message).digest("base64")}.${message.toString("base64")}`;
}
let testEnvironment;

(async () => {
  const port = await reservePort();
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "voxalon-control-plane-"));
  const backupPath = path.join(temporaryRoot, "control-plane.dump"); let identityServer;
  testEnvironment = {
    ...process.env,
    COMPOSE_PROJECT_NAME: project,
    CONTROL_PLANE_HOST_PORT: String(port),
    CONTROL_PLANE_DB_NAME: "voxalon",
    CONTROL_PLANE_MIGRATION_DB_USER: "voxalon_migrator",
    CONTROL_PLANE_MIGRATION_DB_PASSWORD: migrationPassword,
    CONTROL_PLANE_DB_USER: "voxalon_control_plane",
    CONTROL_PLANE_DB_PASSWORD: applicationPassword,
    CONTROL_PLANE_MIGRATION_DATABASE_URL:
      `postgresql://voxalon_migrator:${migrationPassword}@control-plane-db:5432/voxalon`,
    CONTROL_PLANE_DATABASE_URL:
      `postgresql://voxalon_control_plane:${applicationPassword}@control-plane-db:5432/voxalon`,
    CONTROL_PLANE_IDENTITY_SERVICE_TOKEN: internalToken,
    CONTROL_PLANE_ANALYTICS_RECONNECT_GRACE_SECONDS: "1",
    CONTROL_PLANE_ANALYTICS_SWEEP_INTERVAL_MS: "100",
    CONTROL_PLANE_FAKE_COMMERCE_SECRET: fakeCommerceSecret,
    CONTROL_PLANE_YANDEX_GAMES_SECRET: yandexCommerceSecret,
    CONTROL_PLANE_EDGE_NETWORK: `${project}-edge`,
    BUILD_COMMIT: "control-plane-integration",
    BUILD_TIME: "2026-09-20T00:00:00Z",
  };

  try {
    compose(["up", "--build", "-d", "control-plane"], { capture: true });
    const ready = await waitForStatus(port, 200, "ready");
    assert.equal(ready.database.migrationVersion, CONTROL_PLANE_SCHEMA_VERSION);

    if (!accountsOnly) {
      // A second forward-migration run must be a no-op and remain successful.
      compose(["run", "--rm", "control-plane-migrate"]);

      const databaseContainer = compose(["ps", "-q", "control-plane-db"], { capture: true }).toString().trim();
      const inspect = JSON.parse(docker(["inspect", databaseContainer], { capture: true }).toString())[0];
      assert.equal(inspect.NetworkSettings.Ports?.["5432/tcp"] ?? null, null, "PostgreSQL must not publish a host port");

      const foundation = compose([
        "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon",
        "-At", "-c",
        "SELECT (SELECT count(*) FROM information_schema.schemata WHERE schema_name IN ('identity','registry','sessions','analytics','commerce','moderation','operations')) || ':' || (SELECT rolsuper FROM pg_roles WHERE rolname='voxalon_control_plane')",
      ], { capture: true }).toString().trim();
      assert.equal(foundation, "7:false");

      compose([
        "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon",
        "-c", "UPDATE operations.schema_metadata SET version=2 WHERE component='control-plane'",
      ]);
      await waitForStatus(port, 503, "schema_outdated");
      compose([
        "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon",
        "-c", `UPDATE operations.schema_metadata SET version=${CONTROL_PLANE_SCHEMA_VERSION} WHERE component='control-plane'`,
      ]);
      await waitForStatus(port, 200, "ready");

      compose(["stop", "control-plane-db"]);
      await waitForStatus(port, 503, "database_unavailable", 30_000);
      compose(["start", "control-plane-db"]);
      await waitForStatus(port, 200, "ready");
    }

    compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-c",
      "INSERT INTO registry.modes(mode_id, display_name) VALUES ('survival','Survival'),('creative','Creative') ON CONFLICT DO NOTHING; " +
      "INSERT INTO registry.worlds(world_id, package_sha256) VALUES ('11111111-1111-4111-8111-111111111111', repeat('a',64)),('22222222-2222-4222-8222-222222222222', repeat('b',64)),('33333333-3333-4333-8333-333333333333', repeat('c',64)) ON CONFLICT DO NOTHING; " +
      "INSERT INTO registry.servers(server_id,mode_id,world_id,display_name,description,websocket_url,client_version,status) VALUES " +
      "('survival-test','survival','11111111-1111-4111-8111-111111111111','Survival test','survival fixture','ws://survival.invalid/ws','0.1.0','active')," +
      "('creative-test','creative','22222222-2222-4222-8222-222222222222','Creative test','creative fixture','ws://creative.invalid/ws','0.1.0','active')," +
      "('test-server','survival','33333333-3333-4333-8333-333333333333','Identity test','identity fixture','ws://test.invalid/ws','0.1.0','active')," +
      "('disabled-test','survival','11111111-1111-4111-8111-111111111111','Disabled test','disabled fixture','ws://disabled.invalid/ws','0.1.0','disabled') ON CONFLICT DO NOTHING",
    ]);
    const catalog = await fetch(`http://127.0.0.1:${port}/v1/servers?clientVersion=0.1.0`);
    assert.equal(catalog.status, 200);
    const catalogIds = (await catalog.json()).servers.map(server => server.id);
    assert.deepEqual(catalogIds, ["creative-test", "test-server", "survival-test"]);
    assert.equal((await fetch(`http://127.0.0.1:${port}/v1/servers?clientVersion=9.9.9`)).status, 200);
    const incompatibleCatalog = await (await fetch(`http://127.0.0.1:${port}/v1/servers?clientVersion=9.9.9`)).json();
    assert.deepEqual(incompatibleCatalog.servers, []);
    const operatorServiceToken = "c2_operator_service_token_12345678901234567890";
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/registry-upsert-server.js",
      "--server-id", "operator-test", "--mode-id", "survival", "--mode-name", "Survival",
      "--world-id", "11111111-1111-4111-8111-111111111111", "--world-sha256", "a".repeat(64),
      "--name", "Operator test", "--description", "operator fixture", "--websocket-url", "wss://operator.invalid/ws",
      "--cluster-id", "eu-an", "--session-api-url", "https://identity.eu.invalid/v1/guest/session",
      "--client-version", "0.1.0", "--actor", "integration-operator", "--service-id", "operator-test-identity",
    ], { input: operatorServiceToken });
    const audit = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon",
      "-At", "-c", "SELECT actor || ':' || action FROM operations.registry_audit WHERE object_id='operator-test'",
    ], { capture: true }).toString().trim();
    assert.equal(audit, "integration-operator:server.created");
    const clusteredCatalog = await (await fetch(`http://127.0.0.1:${port}/v1/servers?clientVersion=0.1.0`)).json();
    const clusteredServer = clusteredCatalog.servers.find(server => server.id === "operator-test");
    assert.equal(clusteredServer.clusterId, "eu-an");
    assert.equal(clusteredServer.sessionApiUrl, "https://identity.eu.invalid/v1/guest/session");
    assert.equal((await post(port, "/internal/v1/accounts/guest", operatorServiceToken, {})).status, 201);

    const guest = await post(port, "/internal/v1/accounts/guest", internalToken, {});
    assert.equal(guest.status, 201); assert.match(guest.body.accountId, /^[0-9a-f-]{36}$/); assert.match(guest.body.credential, /^vc1_/);
    const clientLaunch = randomUUID(), clientAttempt = randomUUID();
    const clientEvent = { schemaVersion: 2, source: "client", eventId: randomUUID(),
      installation: "a".repeat(64), name: "play_clicked", launchId: clientLaunch,
      attemptId: clientAttempt, occurredAt: new Date().toISOString(), receivedAt: new Date().toISOString() };
    const identityLink = { ...clientEvent, eventId: randomUUID(), source: "identity",
      name: "identity_session_issued", accountId: guest.body.accountId,
      serverId: "operator-test", clusterId: "eu-an" };
    const clientIngest = await post(port, "/internal/v1/analytics/client-events", internalToken,
      { events: [clientEvent, identityLink] });
    assert.deepEqual(clientIngest, { status: 202, body: { accepted: 2, duplicate: 0 } });
    const clientReplay = await post(port, "/internal/v1/analytics/client-events", internalToken,
      { events: [clientEvent, identityLink] });
    assert.deepEqual(clientReplay, { status: 202, body: { accepted: 0, duplicate: 2 } });
    const clientRows = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT count(*) || ':' || count(account_id) FROM analytics.client_events WHERE attempt_id='${clientAttempt}'`,
    ], { capture: true }).toString().trim();
    assert.equal(clientRows, "2:1");
    const warehouseReport = JSON.parse(compose([
      "exec", "-T", "control-plane", "node", "tools/analytics-report.js", "--days", "1",
    ], { capture: true }).toString());
    assert.equal(warehouseReport.clientWarehouse.attempts, 1);
    assert.equal(warehouseReport.clientWarehouse.linked_accounts, 1);
    // C4: a signed provider proof is bound to a short-lived account intent.
    // One hundred concurrent submissions must produce exactly one grant.
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/commerce-upsert-product.js",
      "--product-id", "rubies.100", "--name", "100 Rubies", "--type", "currency", "--currency-code", "RUBY",
      "--currency-amount", "100", "--scope-type", "cluster", "--provider", "fake", "--provider-product-id", "rubies_100",
      "--actor", "integration-operator",
    ]);
    const currencyIntent = await post(port, "/internal/v1/commerce/intents", internalToken, {
      accountId: guest.body.accountId, provider: "fake", providerProductId: "rubies_100",
    });
    assert.equal(currencyIntent.status, 201);
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/commerce-upsert-product.js",
      "--product-id", "rubies.100", "--name", "100 Rubies", "--type", "currency", "--currency-code", "RUBY",
      "--currency-amount", "999", "--scope-type", "cluster", "--provider", "fake", "--provider-product-id", "rubies_100",
      "--actor", "integration-catalog-change",
    ]);
    const { createFakeCommerceProof } = require("../dist/control-plane/commerce-providers");
    const currencyProof = createFakeCommerceProof(fakeCommerceSecret, {
      transactionId: "fake-transaction-100", productId: "rubies_100",
      developerPayload: currencyIntent.body.developerPayload, purchasedAt: new Date().toISOString(),
    });
    const repeated = await Promise.all(Array.from({ length: 100 }, () => post(
      port, "/internal/v1/commerce/purchases/confirm", internalToken,
      { accountId: guest.body.accountId, provider: "fake", proof: currencyProof },
    )));
    assert.equal(repeated.filter(result => result.status === 200).length, 100);
    assert.equal(repeated.filter(result => result.body.duplicate === false).length, 1);
    assert.equal(repeated.filter(result => result.body.duplicate === true).length, 99);
    const commerceState = await post(port, "/internal/v1/commerce/state", internalToken, { accountId: guest.body.accountId });
    assert.deepEqual(commerceState, { status: 200, body: { balances: [{ currencyCode: "RUBY", balance: "100" }], entitlements: [] } },
      "an in-flight purchase must keep the grant snapshot from intent creation");
    const commerceRows = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT (SELECT count(*) FROM commerce.purchases WHERE provider_transaction_id='fake-transaction-100') || ':' || ` +
      `(SELECT count(*) FROM commerce.wallet_ledger WHERE account_id='${guest.body.accountId}') || ':' || ` +
      `(SELECT count(*) FROM commerce.outbox WHERE aggregate_type='purchase')`,
    ], { capture: true }).toString().trim();
    assert.equal(commerceRows, "1:1:1");
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane", "tools/commerce-fault-drill.js",
      "--account-id", guest.body.accountId, "--provider-product-id", "rubies_100",
    ]);
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane", "tools/commerce-reverse-purchase.js",
      "--provider", "fake", "--transaction-id", "fake-transaction-100", "--reason", "refund", "--actor", "integration-refund",
    ]);
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane", "tools/commerce-reverse-purchase.js",
      "--provider", "fake", "--transaction-id", "fake-transaction-100", "--reason", "refund", "--actor", "integration-refund-retry",
    ]);
    await waitForStatus(port, 200, "ready");
    const refundedState = await post(port, "/internal/v1/commerce/state", internalToken, { accountId: guest.body.accountId });
    assert.deepEqual(refundedState.body.balances, [{ currencyCode: "RUBY", balance: "0" }]);
    const reconciliation = JSON.parse(compose([
      "run", "--rm", "--no-deps", "-T", "--entrypoint", "node", "control-plane", "tools/commerce-reconcile.js",
    ], { capture: true }).toString());
    assert.deepEqual(reconciliation, { walletProjectionMismatches: 0, purchaseGrantMismatches: 0 });
    // C5: only a verified Yandex profile can be linked. A signed payment
    // grants once and recovery may replay it without minting another credit.
    const yandexGuest = await post(port, "/internal/v1/accounts/guest", internalToken, {});
    const otherGuest = await post(port, "/internal/v1/accounts/guest", internalToken, {});
    const signedProfile = yandexProof({ uniqueID: "integration-yandex-user" });
    const linkInput = { accountId: yandexGuest.body.accountId, provider: "yandex-games", proof: signedProfile };
    assert.deepEqual(await post(port, "/internal/v1/accounts/providers/link", internalToken, linkInput),
      { status: 200, body: { provider: "yandex-games", linked: true } });
    assert.deepEqual(await post(port, "/internal/v1/accounts/providers/link", internalToken, linkInput),
      { status: 200, body: { provider: "yandex-games", linked: false } });
    assert.equal((await post(port, "/internal/v1/accounts/providers/link", internalToken,
      { ...linkInput, accountId: otherGuest.body.accountId })).status, 409);
    assert.equal((await post(port, "/internal/v1/accounts/providers/link", internalToken,
      { ...linkInput, proof: yandexProof({ uniqueID: "forged" }, "incorrect-secret-1234567890") })).status, 400);
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/commerce-upsert-product.js",
      "--product-id", "rubies.50", "--name", "50 Rubies", "--type", "currency", "--currency-code", "RUBY",
      "--currency-amount", "50", "--scope-type", "cluster", "--provider", "yandex-games",
      "--provider-product-id", "rubies_50", "--actor", "integration-operator",
    ]);
    const yandexIntent = await post(port, "/internal/v1/commerce/intents", internalToken, {
      accountId: yandexGuest.body.accountId, provider: "yandex-games", providerProductId: "rubies_50",
    });
    assert.equal(yandexIntent.status, 201);
    const yandexData = { token: "yandex-purchase-1", product: { id: "rubies_50" }, developerPayload: yandexIntent.body.developerPayload };
    const signedPurchase = yandexProof(yandexData);
    assert.equal((await post(port, "/internal/v1/commerce/purchases/confirm", internalToken, {
      accountId: yandexGuest.body.accountId, provider: "yandex-games", proof: yandexProof(yandexData, "incorrect-secret-1234567890"),
    })).status, 400);
    const yandexGrant = await post(port, "/internal/v1/commerce/purchases/confirm", internalToken, {
      accountId: yandexGuest.body.accountId, provider: "yandex-games", proof: signedPurchase,
    });
    assert.equal(yandexGrant.status, 200); assert.equal(yandexGrant.body.duplicate, false);
    assert.equal(yandexGrant.body.consumable, true);
    assert.equal(yandexGrant.body.providerProductId, "rubies_50");
    const yandexRecovery = await post(port, "/internal/v1/commerce/purchases/recover", internalToken, {
      accountId: yandexGuest.body.accountId, provider: "yandex-games", proof: yandexProof([yandexData]),
    });
    assert.equal(yandexRecovery.status, 200);
    assert.equal(yandexRecovery.body.purchases[0].duplicate, true);
    assert.equal(yandexRecovery.body.rejected, 0);
    assert.equal((await post(port, "/internal/v1/commerce/purchases/confirm", internalToken, {
      accountId: otherGuest.body.accountId, provider: "yandex-games", proof: signedPurchase,
    })).status, 409);
    assert.deepEqual((await post(port, "/internal/v1/commerce/state", internalToken,
      { accountId: yandexGuest.body.accountId })).body.balances, [{ currencyCode: "RUBY", balance: "50" }]);
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane", "tools/commerce-reverse-purchase.js",
      "--provider", "yandex-games", "--transaction-id", "yandex-purchase-1", "--reason", "refund", "--actor", "integration-yandex-refund",
    ]);
    assert.deepEqual((await post(port, "/internal/v1/commerce/state", internalToken,
      { accountId: yandexGuest.body.accountId })).body.balances, [{ currencyCode: "RUBY", balance: "0" }]);
    assert.deepEqual(JSON.parse(compose([
      "run", "--rm", "--no-deps", "-T", "--entrypoint", "node", "control-plane", "tools/commerce-reconcile.js",
    ], { capture: true }).toString()), { walletProjectionMismatches: 0, purchaseGrantMismatches: 0 });
    const backfilledAccountId = "44444444-4444-4444-8444-444444444444";
    const backfillResult = JSON.parse(compose([
      "run", "--rm", "--no-deps", "-T", "--entrypoint", "node", "control-plane",
      "tools/backfill-legacy-analytics-accounts.js", "--confirm-legacy-backfill",
    ], { capture: true, input: `${guest.body.accountId}\n${backfilledAccountId}\n` }).toString());
    assert.deepEqual(backfillResult, { supplied: 2, created: 1, alreadyPresent: 1 });
    const backfilledIdentity = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT account_id || ':' || provider_subject FROM identity.identities WHERE provider='legacy_signed' AND account_id='${backfilledAccountId}'`,
    ], { capture: true }).toString().trim();
    assert.equal(backfilledIdentity, `${backfilledAccountId}:${backfilledAccountId}`);
    // C3: an individual game-server identity can submit only its own sanitized
    // events. Replaying the same batch is accepted without duplicating state.
    const survivalAnalyticsToken = "c3_survival_game_service_token_123456789012345";
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/registry-upsert-server.js",
      "--server-id", "operator-test", "--mode-id", "survival", "--mode-name", "Survival",
      "--world-id", "11111111-1111-4111-8111-111111111111", "--world-sha256", "a".repeat(64),
      "--name", "Operator test", "--description", "operator fixture", "--websocket-url", "wss://operator.invalid/ws",
      "--cluster-id", "eu-an", "--session-api-url", "https://identity.eu.invalid/v1/guest/session",
      "--client-version", "0.1.0", "--actor", "integration-operator", "--service-id", "operator-test-game", "--service-role", "game-server",
    ], { input: survivalAnalyticsToken });
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane-migrate", "tools/commerce-upsert-product.js",
      "--product-id", "premium.no_ads", "--name", "No ads", "--type", "entitlement", "--entitlement-code", "no_ads",
      "--scope-type", "cluster", "--provider", "fake", "--provider-product-id", "no_ads", "--actor", "integration-operator",
    ]);
    const entitlementIntent = await post(port, "/internal/v1/commerce/intents", internalToken, {
      accountId: guest.body.accountId, provider: "fake", providerProductId: "no_ads",
    });
    const entitlementProof = createFakeCommerceProof(fakeCommerceSecret, {
      transactionId: "fake-entitlement-1", productId: "no_ads",
      developerPayload: entitlementIntent.body.developerPayload, purchasedAt: new Date().toISOString(),
    });
    assert.equal((await post(port, "/internal/v1/commerce/purchases/confirm", internalToken, {
      accountId: guest.body.accountId, provider: "fake", proof: entitlementProof,
    })).status, 200);
    const entitlementCheck = await post(port, "/internal/v1/commerce/entitlements/check", survivalAnalyticsToken, {
      accountId: guest.body.accountId, entitlementCode: "no_ads",
    });
    assert.deepEqual(entitlementCheck, { status: 200, body: { granted: true } });
    assert.equal((await post(port, "/internal/v1/commerce/entitlements/check", internalToken, {
      accountId: guest.body.accountId, entitlementCode: "no_ads",
    })).status, 401, "identity-service tokens cannot impersonate game-server entitlement checks");
    const entitledSnapshot = await post(port, "/internal/v1/commerce/account-snapshot", survivalAnalyticsToken, {
      accountId: guest.body.accountId,
    });
    assert.equal(entitledSnapshot.status, 200);
    assert.equal(Number(entitledSnapshot.body.revision) >= 1, true);
    assert.deepEqual(entitledSnapshot.body.balances, [{ currencyCode: "RUBY", balance: "0" }]);
    assert.deepEqual(entitledSnapshot.body.entitlements, ["no_ads"],
      "the game server receives only account-wide state applicable to its registered scope");
    assert.equal((await post(port, "/internal/v1/commerce/account-snapshot", internalToken, {
      accountId: guest.body.accountId,
    })).status, 401, "identity-service tokens cannot read a game-server account projection");
    compose([
      "run", "--rm", "--no-deps", "--entrypoint", "node", "control-plane", "tools/commerce-reverse-purchase.js",
      "--provider", "fake", "--transaction-id", "fake-entitlement-1", "--reason", "chargeback", "--actor", "integration-chargeback",
    ]);
    assert.deepEqual(await post(port, "/internal/v1/commerce/entitlements/check", survivalAnalyticsToken, {
      accountId: guest.body.accountId, entitlementCode: "no_ads",
    }), { status: 200, body: { granted: false } });
    const reversedSnapshot = await post(port, "/internal/v1/commerce/account-snapshot", survivalAnalyticsToken, {
      accountId: guest.body.accountId,
    });
    assert.equal(reversedSnapshot.status, 200);
    assert.equal(Number(reversedSnapshot.body.revision), Number(entitledSnapshot.body.revision) + 1,
      "a reversal invalidates a previously cached account projection");
    assert.deepEqual(reversedSnapshot.body.entitlements, []);
    const connectionOne = "11111111-1111-4111-8111-111111111112";
    const analyticsStart = new Date();
    const recoveredLegacyAnalyticsId = "6b0c1a79-3c5a-4e1d-94e4-8f565070d0e3";
    const recoveredLegacyAnalytics = await post(port, "/internal/v1/analytics/events", survivalAnalyticsToken, { events: [{
      eventId: "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee", type: "session_join", playerId: recoveredLegacyAnalyticsId,
      connectionId: "66666666-6666-4666-8666-666666666666", occurredAt: analyticsStart.toISOString(),
    }] });
    assert.deepEqual(recoveredLegacyAnalytics, { status: 202, body: { accepted: 1, duplicate: 0 } },
      "a verified legacy session join must recover its account row instead of poisoning the outbox");
    const recoveredLegacyAccount = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT (SELECT count(*) FROM identity.accounts WHERE account_id='${recoveredLegacyAnalyticsId}') || ':' || ` +
      `(SELECT count(*) FROM identity.identities WHERE account_id='${recoveredLegacyAnalyticsId}')`,
    ], { capture: true }).toString().trim();
    assert.equal(recoveredLegacyAccount, "1:0", "telemetry recovery must not mint an identity or a browser credential");
    const analyticsEvents = [
      { eventId: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", type: "session_join", playerId: guest.body.accountId, connectionId: connectionOne, occurredAt: analyticsStart.toISOString(), payload: { platform: "webgl", client_build: "0.1.0", server_build: "integration-commit", content_version: "1:hash", world_id: "integration-world", device_type: "desktop", language: "ru", experiment_variant: "control", attempt_id: clientAttempt, launch_id: clientLaunch, installation: "a".repeat(64) } },
      { eventId: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", type: "craft", playerId: guest.body.accountId, connectionId: connectionOne, occurredAt: new Date(analyticsStart.getTime() + 1_000).toISOString(), payload: { recipe_id: "wood_pickaxe", count: 1 } },
    ];
    assert.equal((await post(port, "/internal/v1/analytics/events", operatorServiceToken, { events: analyticsEvents })).status, 401);
    const firstAnalytics = await post(port, "/internal/v1/analytics/events", survivalAnalyticsToken, { events: analyticsEvents });
    assert.deepEqual(firstAnalytics, { status: 202, body: { accepted: 2, duplicate: 0 } });
    const recordedBuild = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT metadata->>'client_build' FROM sessions.connection_segments WHERE connection_id='${connectionOne}'`,
    ], { capture: true }).toString().trim();
    assert.equal(recordedBuild, "0.1.0", "connection metadata must survive ingestion for gameplay-event attribution");
    const joinedWarehouseReport = JSON.parse(compose([
      "exec", "-T", "control-plane", "node", "tools/analytics-report.js", "--days", "1",
    ], { capture: true }).toString());
    assert.equal(joinedWarehouseReport.clientWarehouse.joined_attempts, 1,
      "a client attempt must join a ticket-authenticated game session by account, server and signed IDs");
    const orphanLeave = await post(port, "/internal/v1/analytics/events", survivalAnalyticsToken, { events: [
      { eventId: "dddddddd-dddd-4ddd-8ddd-dddddddddddd", type: "session_leave", playerId: guest.body.accountId, connectionId: "33333333-3333-4333-8333-333333333334", occurredAt: analyticsStart.toISOString() },
    ] });
    assert.deepEqual(orphanLeave, { status: 202, body: { accepted: 1, duplicate: 0 } }, "a stale leave must not poison the server outbox");
    const replayAnalytics = await post(port, "/internal/v1/analytics/events", survivalAnalyticsToken, { events: analyticsEvents });
    assert.deepEqual(replayAnalytics, { status: 202, body: { accepted: 0, duplicate: 2 } });
    const reconnectAnalytics = await post(port, "/internal/v1/analytics/events", survivalAnalyticsToken, { events: [
      { eventId: "cccccccc-cccc-4ccc-8ccc-cccccccccccc", type: "session_join", playerId: guest.body.accountId, connectionId: "22222222-2222-4222-8222-222222222223", occurredAt: new Date(analyticsStart.getTime() + 2_000).toISOString() },
    ] });
    assert.deepEqual(reconnectAnalytics, { status: 202, body: { accepted: 1, duplicate: 0 } });
    const reconnectState = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT (SELECT count(*) FROM sessions.play_sessions WHERE account_id='${guest.body.accountId}') || ':' || ` +
      `(SELECT count(*) FROM sessions.connection_segments c JOIN sessions.play_sessions p ON p.play_session_id=c.play_session_id WHERE p.account_id='${guest.body.accountId}') || ':' || ` +
      `(SELECT count(*) FROM analytics.gameplay_events WHERE account_id='${guest.body.accountId}')`,
    ], { capture: true }).toString().trim();
    assert.equal(reconnectState, "1:2:1", "focus reconnect must create a new segment, not a new play session");
    compose(["exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-c",
      `UPDATE sessions.play_sessions SET last_seen_at=current_timestamp - interval '2 seconds' WHERE account_id='${guest.body.accountId}'`,
    ]);
    await new Promise(resolve => setTimeout(resolve, 400));
    const timedOut = compose(["exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-At", "-c",
      `SELECT end_reason FROM sessions.play_sessions WHERE account_id='${guest.body.accountId}'`,
    ], { capture: true }).toString().trim();
    assert.equal(timedOut, "timeout", "a crashed connection must close through the timeout sweep");
    const guestRefresh = await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: guest.body.credential });
    assert.deepEqual(guestRefresh, { status: 200, body: { accountId: guest.body.accountId, expiresAt: guest.body.expiresAt } });
    assert.equal((await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: guest.body.accountId })).status, 401);
    compose(["restart", "control-plane"]); await waitForStatus(port, 200, "ready");
    assert.equal((await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: guest.body.credential })).body.accountId, guest.body.accountId);

    const legacyId = "5d2c5990-22f2-4b11-b8d9-a7d9d33c1c80";
    const legacy = await post(port, "/internal/v1/accounts/legacy", internalToken, { accountId: legacyId });
    assert.equal(legacy.status, 200); assert.equal(legacy.body.accountId, legacyId);
    const rotated = await post(port, "/internal/v1/accounts/credentials/rotate", internalToken, { credential: legacy.body.credential });
    assert.equal(rotated.status, 200); assert.equal(rotated.body.accountId, legacyId);
    assert.equal((await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: legacy.body.credential })).status, 401);
    await post(port, "/internal/v1/accounts/credentials/revoke", internalToken, { credential: rotated.body.credential });
    assert.equal((await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: rotated.body.credential })).status, 401);

    const expired = await post(port, "/internal/v1/accounts/guest", internalToken, {});
    compose(["exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon", "-c", `UPDATE identity.refresh_credentials SET expires_at=current_timestamp - interval '1 second' WHERE account_id='${expired.body.accountId}'`]);
    assert.equal((await post(port, "/internal/v1/accounts/refresh", internalToken, { credential: expired.body.credential })).status, 401);

    const identityPort = await reservePort();
    const keys = generateKeyPairSync("ed25519", { privateKeyEncoding: { type: "pkcs8", format: "pem" }, publicKeyEncoding: { type: "spki", format: "pem" } });
    const privateKeyPath = path.join(temporaryRoot, "identity-private.pem"), publicKeyPath = path.join(temporaryRoot, "identity-public.pem");
    await writeFile(privateKeyPath, keys.privateKey); await writeFile(publicKeyPath, keys.publicKey);
    identityServer = spawn(process.execPath, [path.join(root, "dist", "identity-service.js")], { cwd: root, env: { ...process.env, PORT: String(identityPort), IDENTITY_ISSUER: "integration-identity", IDENTITY_KEY_ID: "test", IDENTITY_PRIVATE_KEY_PATH: privateKeyPath, IDENTITY_PUBLIC_KEY_PATH: publicKeyPath, GAME_SERVER_ID: "test-server", CLUSTER_ID: "default", GAME_WEBSOCKET_URL: "ws://test.invalid/ws", CONTROL_PLANE_URL: `http://127.0.0.1:${port}`, CONTROL_PLANE_IDENTITY_SERVICE_TOKEN: internalToken, IDENTITY_SERVER_SELECTION_MODE: "auto" }, stdio: "ignore" });
    await waitForIdentity(identityPort);
    const directoryResponse = await fetch(`http://127.0.0.1:${identityPort}/v1/servers?clientVersion=0.1.0&uiVersion=1&recentServerId=survival-test`);
    assert.equal(directoryResponse.status, 200);
    const directory = await directoryResponse.json();
    assert.equal(directory.launchMode, "select");
    assert.equal(directory.directServerId, "");
    assert.equal(directory.serverSelectorWindow.id, "identity.server_selector");
    const recentServerButton = directory.serverSelectorWindow.primitives.find(value =>
      value.kind === "button" && value.actionId === "identity.connect" && value.selection === "survival-test");
    assert.ok(recentServerButton);
    const recentBadge = directory.serverSelectorWindow.primitives.find(value => value.id === `${recentServerButton.id.replace(/\.button$/, "")}.recent`);
    assert.equal(recentBadge.textI18n.en, "Recent");
    const onlineBadge = directory.serverSelectorWindow.primitives.find(value => value.id === `${recentServerButton.id.replace(/\.button$/, "")}.online`);
    assert.match(onlineBadge.text, /^Игроков: \d+$/);
    assert.ok(directory.uiState);
    assert.ok(directory.uiRevision > 0);
    const refreshUi = async (body) => {
      const response = await fetch(`http://127.0.0.1:${identityPort}/v1/ui/refresh`, {
        method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(body),
      });
      return { status: response.status, body: await response.json() };
    };
    const creativeTab = await refreshUi({ clientVersion: "0.1.0", uiVersion: 1,
      windowId: directory.serverSelectorWindow.id, revision: directory.uiRevision,
      uiState: directory.uiState, actionId: "identity.mode", selection: "creative" });
    assert.equal(creativeTab.status, 200);
    assert.equal(creativeTab.body.changed, true);
    assert.deepEqual(creativeTab.body.window.primitives.filter(value => value.actionId === "identity.connect")
      .map(value => value.selection), ["creative-test"]);
    const unchangedTab = await refreshUi({ clientVersion: "0.1.0", uiVersion: 1,
      windowId: creativeTab.body.windowId, revision: creativeTab.body.uiRevision,
      uiState: creativeTab.body.uiState, actionId: "", selection: "" });
    assert.equal(unchangedTab.status, 200);
    assert.equal(unchangedTab.body.changed, false);
    assert.equal(unchangedTab.body.window, undefined);
    const invalidTab = await refreshUi({ clientVersion: "0.1.0", uiVersion: 1,
      windowId: directory.serverSelectorWindow.id, revision: directory.uiRevision,
      uiState: directory.uiState + "x", actionId: "identity.mode", selection: "creative" });
    assert.equal(invalidTab.status, 400);
    const session = async (credential, clusterId = "default") => {
      const response = await fetch(`http://127.0.0.1:${identityPort}/v1/guest/session`, { method: "POST", headers: credential ? { authorization: `Bearer ${credential}`, "content-type": "application/json" } : { "content-type": "application/json" }, body: JSON.stringify({ serverId: "test-server", clusterId }) });
      return { status: response.status, body: await response.json() };
    };
    const browser = await session(); assert.equal(browser.status, 200); assert.match(browser.body.identityCredential, /^vc1_/); assert.equal(browser.body.clusterId, "default");
    const browserLink = await fetch(`http://127.0.0.1:${identityPort}/v1/identity/providers/link`, {
      method: "POST", headers: { authorization: `Bearer ${browser.body.identityCredential}`, "content-type": "application/json" },
      body: JSON.stringify({ clusterId: "default", provider: "yandex-games", proof: yandexProof({ uniqueID: "integration-browser-user" }) }),
    });
    assert.equal(browserLink.status, 200);
    assert.deepEqual(await browserLink.json(), { provider: "yandex-games", linked: true });
    assert.equal((await fetch(`http://127.0.0.1:${identityPort}/v1/identity/providers/link`, {
      method: "POST", headers: { authorization: `Bearer ${browser.body.identityCredential}`, "content-type": "application/json" },
      body: JSON.stringify({ clusterId: "other", provider: "yandex-games", proof: yandexProof({ uniqueID: "integration-browser-user" }) }),
    })).status, 409);
    const browserCommerceState = await fetch(`http://127.0.0.1:${identityPort}/v1/commerce/state`, {
      method: "POST", headers: { authorization: `Bearer ${browser.body.identityCredential}`, "content-type": "application/json" },
      body: JSON.stringify({ clusterId: "default" }),
    });
    assert.equal(browserCommerceState.status, 200);
    assert.deepEqual(await browserCommerceState.json(), { balances: [], entitlements: [] });
    assert.equal((await fetch(`http://127.0.0.1:${identityPort}/v1/commerce/state`, {
      method: "POST", headers: { authorization: `Bearer ${browser.body.identityCredential}`, "content-type": "application/json" },
      body: JSON.stringify({ clusterId: "another-cluster" }),
    })).status, 409);
    assert.equal((await session(browser.body.identityCredential, "ru-an")).status, 409);
    const reconnect = await session(browser.body.identityCredential); assert.equal(reconnect.status, 200); assert.equal(reconnect.body.playerId, browser.body.playerId);
    const creativeSession = async credential => {
      const response = await fetch(`http://127.0.0.1:${identityPort}/v1/guest/session`, { method: "POST", headers: { authorization: `Bearer ${credential}`, "content-type": "application/json" }, body: JSON.stringify({ serverId: "creative-test", clientVersion: "0.1.0" }) });
      return { status: response.status, body: await response.json() };
    };
    const creativeTicket = await creativeSession(browser.body.identityCredential); assert.equal(creativeTicket.status, 200); assert.equal(creativeTicket.body.webSocketUrl, "ws://creative.invalid/ws");
    const { verifySignedToken } = require("../dist/signed-token");
    assert.equal(verifySignedToken(creativeTicket.body.sessionTicket, keys.publicKey, { issuer: "integration-identity", audience: "voxalon-game", type: "session", serverId: "creative-test", clusterId: "default" }).serverId, "creative-test");
    assert.throws(() => verifySignedToken(creativeTicket.body.sessionTicket, keys.publicKey, { issuer: "integration-identity", audience: "voxalon-game", type: "session", serverId: "survival-test", clusterId: "default" }));
    assert.throws(() => verifySignedToken(creativeTicket.body.sessionTicket, keys.publicKey, { issuer: "integration-identity", audience: "voxalon-game", type: "session", serverId: "creative-test", clusterId: "ru-an" }));
    const disabledSession = await fetch(`http://127.0.0.1:${identityPort}/v1/guest/session`, { method: "POST", headers: { authorization: `Bearer ${browser.body.identityCredential}`, "content-type": "application/json" }, body: JSON.stringify({ serverId: "disabled-test", clientVersion: "0.1.0" }) });
    assert.equal(disabledSession.status, 404);
    const { issueSignedToken } = require("../dist/signed-token");
    const browserLegacyId = "2f426c00-d60d-4eb3-b472-266d441ae9c6", now = Math.floor(Date.now() / 1_000);
    const legacyCredential = issueSignedToken({ iss: "integration-identity", aud: "voxalon-identity", sub: browserLegacyId, typ: "identity", iat: now, exp: now + 3600 }, keys.privateKey, "test");
    const migratedBrowser = await session(legacyCredential); assert.equal(migratedBrowser.status, 200); assert.equal(migratedBrowser.body.playerId, browserLegacyId); assert.match(migratedBrowser.body.identityCredential, /^vc1_/);
    await post(port, "/internal/v1/accounts/credentials/revoke", internalToken, { credential: migratedBrowser.body.identityCredential });
    const resetBrowser = await session(migratedBrowser.body.identityCredential);
    assert.equal(resetBrowser.status, 200); assert.equal(resetBrowser.body.identityReset, true);
    assert.notEqual(resetBrowser.body.playerId, browserLegacyId); assert.match(resetBrowser.body.identityCredential, /^vc1_/);
    const resetReconnect = await session(resetBrowser.body.identityCredential);
    assert.equal(resetReconnect.status, 200); assert.equal(resetReconnect.body.identityReset, false);
    assert.equal(resetReconnect.body.playerId, resetBrowser.body.playerId);
    const malformedReset = await session("stale-or-unknown-client-credential");
    assert.equal(malformedReset.status, 200); assert.equal(malformedReset.body.identityReset, true);
    assert.notEqual(malformedReset.body.playerId, resetBrowser.body.playerId);

    if (!accountsOnly) {
      compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon",
      "-c", "CREATE TABLE operations.restore_probe(value text PRIMARY KEY); INSERT INTO operations.restore_probe VALUES ('backup-ok')",
    ]);
    const backup = compose([
      "exec", "-T", "control-plane-db", "pg_dump", "-U", "voxalon_migrator", "-d", "voxalon",
      "-Fc", "--no-owner",
    ], { capture: true });
    await writeFile(backupPath, backup);
    compose(["exec", "-T", "control-plane-db", "createdb", "-U", "voxalon_migrator", "voxalon_restore_test"]);
    compose([
      "exec", "-T", "control-plane-db", "pg_restore", "-U", "voxalon_migrator", "-d", "voxalon_restore_test",
      "--no-owner", "--exit-on-error",
    ], { input: backup });
    const restored = compose([
      "exec", "-T", "control-plane-db", "psql", "-U", "voxalon_migrator", "-d", "voxalon_restore_test",
      "-At", "-c", "SELECT value FROM operations.restore_probe",
    ], { capture: true }).toString().trim();
    assert.equal(restored, "backup-ok");
    const restoredRuntimeAccess = compose([
      "exec", "-T", "-e", `PGPASSWORD=${applicationPassword}`, "control-plane-db", "psql",
      "-h", "127.0.0.1", "-U", "voxalon_control_plane", "-d", "voxalon_restore_test",
      "-At", "-c", "SELECT version FROM operations.schema_metadata WHERE component='control-plane'",
    ], { capture: true }).toString().trim();
    assert.equal(restoredRuntimeAccess, String(CONTROL_PLANE_SCHEMA_VERSION));
    }

    console.log("Control-plane accounts, identity bridge, PostgreSQL integration and backup/restore passed");
  } catch (error) {
    try { compose(["logs", "--no-color"]); } catch { /* Preserve the original failure. */ }
    throw error;
  } finally {
    await stop(identityServer);
    try { compose(["down", "--volumes", "--remove-orphans"]); } catch (error) {
      console.error("Failed to remove isolated control-plane test stack", error);
    }
    for (const service of ["control-plane", "control-plane-migrate"]) {
      try { docker(["image", "rm", `${project}-${service}:latest`], { capture: true }); } catch {
        // The image may not exist when a build fails before export.
      }
    }
    await rm(temporaryRoot, { recursive: true, force: true });
  }
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
