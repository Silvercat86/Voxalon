const { spawn } = require("node:child_process");
const { createHash } = require("node:crypto");
const { mkdtemp, rm, writeFile } = require("node:fs/promises");
const net = require("node:net");
const http = require("node:http");
const os = require("node:os");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const unitTests = [
  "world-package.test.js",
  "world-install.test.js",
  "world-readiness.test.js",
  "world-readiness.integration.js",
  "spawn-validation.test.js",
  "auto-mine.test.js",
  "world-state.test.js",
  "admin-chunk-import.test.js",
  "block-entity-store.test.js",
  "block-container-handles.test.js",
  "furnace-service.test.js",
  "furnace-revision.test.js",
  "furnace-slot-rules.test.js",
  "furnace-operation-queue.test.js",
  "drop-entity-store.test.js",
  "drop-motion.test.js",
  "drop-pickup.test.js",
  "drop-throw.test.js",
  "drop-change-batch.test.js",
  "spatial-index.test.js",
  "content-id-validation.test.js",
  "player-inventory.test.js",
  "authoritative-position.test.js",
  "starter-loadout.test.js",
  "tutorial-pack.test.js",
  "player-state-store.test.js",
  "rewarded-ad-rewards.test.js",
  "ownership-handoff.test.js",
  "connection-action-budget.test.js",
  "durable-item-journal.test.js",
  "durable-item-recovery.test.js",
  "global-furnace-recovery.test.js",
  "block-action-rules.test.js",
  "block-service.test.js",
  "movement-rules.test.js",
  "anarchy-policy.test.js",
  "claim-store.test.js",
  "explosion-rules.test.js",
  "dynamite-service.test.js",
  "meteor-loot.test.js",
  "meteor-event.test.js",
  "event-ui-registry.test.js",
  "world-event-system.test.js",
  "door-rules.test.js",
  "chat-rules.test.js",
  "moderation-store.test.js",
  "transport-policy.test.js",
  "public-cors.test.js",
  "server-telemetry.test.js",
  "session-interaction-analytics.test.js",
  "meteor-participation-analytics.test.js",
  "raid-loot-analytics.test.js",
  "server-logging.test.js",
  "guest-identity-store.test.js",
  "signed-token.test.js",
  "fixed-window-rate-limiter.test.js",
  "monitoring-auth.test.js",
  "central-analytics-emitter.test.js",
  "central-commerce-catalog.test.js",
  "central-account-projection.test.js",
  "analytics-report.test.js",
  "commerce-providers.test.js",
  "commerce-recovery.test.js",
  "identity-providers.test.js",
  "control-plane-readiness.test.js",
  "control-plane-http.test.js",
  "death-respawn.test.js",
  "death-analytics.test.js",
  "life-state-rules.test.js",
  "health-rules.test.js",
  "content-registry.test.js",
  "progression-content.test.js",
  "first-progression.test.js",
  "mining-rules.test.js",
  "block-loot.test.js",
  "combat-rules.test.js",
  "combat-service.test.js",
  "crafting-service.test.js",
  "shop-service.test.js",
  "server-ui-service.test.js",
  "server-ui-delta.test.js",
  "server-selector-ui.test.js",
  "identity-ui-http.test.js",
  "primitive-ui-pack.test.js",
  "primitive-ui-extended.test.js",
  "chest-ui.test.js",
  "furnace-ui.test.js",
  "region-ui-v2.test.js",
];

function runNode(script, environment = process.env) {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, [path.join(__dirname, script)], {
      cwd: root,
      env: environment,
      stdio: "inherit",
    });
    child.once("error", reject);
    child.once("exit", (code, signal) => {
      if (code === 0) resolve();
      else reject(new Error(`${script} exited with ${code ?? signal}`));
    });
  });
}

function reservePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.unref();
    probe.once("error", reject);
    probe.listen(0, "127.0.0.1", () => {
      const address = probe.address();
      const port = typeof address === "object" && address !== null ? address.port : 0;
      probe.close(error => error ? reject(error) : resolve(port));
    });
  });
}

function waitForServer(child, port, output) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      cleanup();
      reject(new Error(`Server did not start on port ${port}\n${output.join("")}`));
    }, 10_000);

    function onData(data) {
      const text = data.toString();
      output.push(text);
      if (text.includes("WebSocket server listening")) {
        cleanup();
        resolve();
      }
    }

    function onExit(code, signal) {
      cleanup();
      reject(new Error(`Server exited before startup with ${code ?? signal}\n${output.join("")}`));
    }

    function cleanup() {
      clearTimeout(timeout);
      child.stdout.off("data", onData);
      child.off("exit", onExit);
    }

    child.stdout.on("data", onData);
    child.once("exit", onExit);
  });
}

function requestResponse(port, path, headers = {}) {
  return new Promise((resolve, reject) => {
    const request = http.get({ host: "127.0.0.1", port, path, headers }, response => {
      let body = "";
      response.on("data", chunk => { body += chunk; });
      response.once("end", () => resolve({ status: response.statusCode, body }));
    });
    request.once("error", reject);
    request.setTimeout(2_000, () => request.destroy(new Error(`Timed out requesting ${path}`)));
  });
}

async function requestStatus(port, path, headers = {}) {
  return (await requestResponse(port, path, headers)).status;
}

async function waitForReadiness(port) {
  const deadline = Date.now() + 10_000;
  let lastStatus = 0;
  while (Date.now() < deadline) {
    lastStatus = await requestStatus(port, "/internal/readyz");
    if (lastStatus === 200) return;
    await new Promise(resolve => setTimeout(resolve, 25));
  }
  throw new Error(`Server readiness did not succeed (last /readyz status: ${lastStatus})`);
}

function stopServer(child) {
  if (child.exitCode !== null || child.signalCode !== null) return Promise.resolve();
  return new Promise(resolve => {
    const forceTimer = setTimeout(() => child.kill("SIGKILL"), 10_000);
    child.once("exit", () => {
      clearTimeout(forceTimer);
      resolve();
    });
    child.kill("SIGTERM");
  });
}

async function runIntegrationTest() {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "minecraft-server-test-"));
  const port = await reservePort();
  const output = [];
  const testX = 52;
  const soakFurnaces = Math.max(1, Number.parseInt(process.env.FURNACE_SOAK_FURNACES ?? "1", 10) || 1);
  const adminPath = path.join(temporaryRoot, "admin-world.json");
  const monitoringToken = "integration-monitoring-token-with-more-than-32-characters";
  const monitoringHash = createHash("sha256").update(monitoringToken).digest("hex");
  const fixtureBlocks = { [`${testX},20,29`]: 17, [`${testX},20,27`]: 15 };
  for (let index = 1; index < soakFurnaces; index++) fixtureBlocks[`${testX + index * 3},20,27`] = 15;
  await writeFile(adminPath, JSON.stringify({ version: 1, revision: 1, blocks: fixtureBlocks }));
  const environment = {
    ...process.env,
    PORT: String(port),
    WORLD_PATH: path.join(temporaryRoot, "world.json"),
    WORLD_BASE_PATH: path.join(temporaryRoot, "base-world.json"),
    WORLD_ADMIN_PATH: adminPath,
    WORLD_BASE_REGION_PATH: path.join(temporaryRoot, "base-regions"),
    WORLD_ADMIN_REGION_PATH: path.join(temporaryRoot, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(temporaryRoot, "gameplay-regions"),
    INVENTORY_PATH: path.join(temporaryRoot, "players"),
    PLAYER_STATE_PATH: path.join(temporaryRoot, "player-states"),
    ITEM_JOURNAL_PATH: path.join(temporaryRoot, "item-transactions.json"),
    GUEST_IDENTITY_PATH: path.join(temporaryRoot, "guest-identities.json"),
    STARTER_ITEMS: "504:1,605:1,606:1,607:1,608:1,2:32,5:2,7:4,1801:2,1101:1,13:2,1802:2",
    DEATH_INVENTORY_DROP_CHANCE_PERCENT: "100",
    DEATH_ARMOR_DROP_CHANCE_PERCENT: "50",
    TEST_BLOCK_ID: "2",
    TEST_DROP_ITEM_ID: "8",
    TEST_BREAK_WAIT_MS: "4100",
    // Keep protocol actions near their fixture world. Production uses the default
    // center-world spawn verified by player-state-store.test.js.
    SPAWN_X: "40",
    SPAWN_Y: "20",
    SPAWN_Z: "30",
    SPAWN_SAFE_RADIUS: "0",
    SPAWN_BUILD_PROTECTION_RADIUS: "0", // fixture edits blocks close to its synthetic Spawn
    LOAD_TEST_MODE: "1",
    ONLINE_INTERSTITIAL_INTERVAL_MS: "1000",
    REAL_MONEY_PURCHASES_ENABLED: "1", // exercise the donation UI in this protocol fixture
    TEST_X: String(testX),
    MONITORING_TOKEN_HASHES: `owner:${monitoringHash}`,
    BUILD_COMMIT: "integration-commit",
    BUILD_TIME: "2026-09-17T00:00:00Z",
    WORLD_ID: "integration-world",
    WORLD_PACKAGE_SHA256: "integration-world-sha256",
  };
  const server = spawn(process.execPath, [path.join(root, "dist", "index.js")], {
    cwd: root,
    env: environment,
    stdio: ["ignore", "pipe", "pipe"],
  });
  server.stdout.on("data", data => output.push(data.toString()));
  server.stderr.on("data", data => output.push(data.toString()));

  try {
    await waitForServer(server, port, output);
    if (await requestStatus(port, "/internal/readyz") !== 200) throw new Error("Server internal readiness did not report ready");
    if (await requestStatus(port, "/healthz") !== 401) throw new Error("Public health endpoint accepted a missing token");
    const authorization = { authorization: `Bearer ${monitoringToken}` };
    if (await requestStatus(port, "/healthz", authorization) !== 200) throw new Error("Public health endpoint rejected a valid token");
    const version = await requestResponse(port, "/versionz", authorization);
    if (version.status !== 200) throw new Error(`Version endpoint returned ${version.status}`);
    const versionBody = JSON.parse(version.body);
    if (versionBody.build?.commit !== "integration-commit" || versionBody.world?.id !== "integration-world")
      throw new Error(`Version endpoint returned unexpected metadata: ${version.body}`);
    await waitForReadiness(port);
    await runNode("protocol.integration.js", {
      ...environment,
      SERVER_URL: `ws://127.0.0.1:${port}`,
    });
    await runNode("server-ui-patch.integration.js", {
      ...environment,
      SERVER_URL: `ws://127.0.0.1:${port}`,
    });
    await runNode("rewarded-ad.integration.js", {
      ...environment,
      SERVER_URL: `ws://127.0.0.1:${port}`,
    });
    await runNode("interstitial-menu.integration.js", {
      ...environment,
      SERVER_URL: `ws://127.0.0.1:${port}`,
    });
  } catch (error) {
    const logs = output.join("").trim();
    if (logs) console.error(`Server output:\n${logs}`);
    throw error;
  } finally {
    await stopServer(server);
    await rm(temporaryRoot, { recursive: true, force: true });
  }
}

async function runFurnaceFaultIntegration(scenario, failures, delayMs = 0) {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), `minecraft-furnace-${scenario}-`));
  const port = await reservePort();
  const output = [];
  const testX = 72;
  const adminPath = path.join(temporaryRoot, "admin-world.json");
  await writeFile(adminPath, JSON.stringify({ version: 1, revision: 1, blocks: { [`${testX},20,27`]: 15 } }));
  const environment = {
    ...process.env,
    PORT: String(port), WORLD_PATH: path.join(temporaryRoot, "world.json"),
    WORLD_BASE_PATH: path.join(temporaryRoot, "base-world.json"), WORLD_ADMIN_PATH: adminPath,
    WORLD_BASE_REGION_PATH: path.join(temporaryRoot, "base-regions"), WORLD_ADMIN_REGION_PATH: path.join(temporaryRoot, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(temporaryRoot, "gameplay-regions"), INVENTORY_PATH: path.join(temporaryRoot, "players"),
    ITEM_JOURNAL_PATH: path.join(temporaryRoot, "item-transactions.json"),
    GUEST_IDENTITY_PATH: path.join(temporaryRoot, "guest-identities.json"),
    STARTER_ITEMS: "504:1,605:1,606:1,607:1,608:1,2:32,5:2,7:4,1801:2,1101:1,13:2,1802:2",
    SPAWN_X: String(testX), SPAWN_Y: "20", SPAWN_Z: "30", SPAWN_SAFE_RADIUS: "0", LOAD_TEST_MODE: "1", TEST_X: String(testX),
    ENABLE_SERVER_METRICS: "1",
    FURNACE_TEST_PERSIST_FAILS: String(failures), FURNACE_TEST_PERSIST_DELAY_MS: String(delayMs),
  };
  const server = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
  server.stdout.on("data", data => output.push(data.toString()));
  server.stderr.on("data", data => output.push(data.toString()));
  try {
    await waitForServer(server, port, output);
    await waitForReadiness(port);
    await runNode("furnace-fault.integration.js", { ...environment, SERVER_URL: `ws://127.0.0.1:${port}`, FURNACE_FAULT_SCENARIO: scenario });
    await new Promise(resolve => setTimeout(resolve, 1_100));
    const metrics = output.flatMap(text => text.split(/\r?\n/)).flatMap(line => {
      try { const parsed = JSON.parse(line); return parsed.metric === "server" ? [parsed] : []; } catch { return []; }
    });
    const latest = metrics.at(-1);
    if (latest?.furnaceViewerSubscriptions !== 0 || latest?.furnaceOperationQueueActiveKeys !== 0)
      throw new Error(`${scenario} leaked furnace viewers or queue keys: ${JSON.stringify(latest)}`);
  } catch (error) {
    const logs = output.join("").trim(); if (logs) console.error(`Server output (${scenario}):\n${logs}`);
    throw error;
  } finally {
    await stopServer(server);
    await rm(temporaryRoot, { recursive: true, force: true });
  }
}

async function runFurnaceRestartRecoveryIntegration() {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "minecraft-furnace-restart-"));
  const port = await reservePort(), output = [], testX = 73;
  const adminPath = path.join(temporaryRoot, "admin-world.json");
  await writeFile(adminPath, JSON.stringify({ version: 1, revision: 1, blocks: { [`${testX},20,27`]: 15 } }));
  const environment = {
    ...process.env, PORT: String(port), WORLD_PATH: path.join(temporaryRoot, "world.json"), WORLD_BASE_PATH: path.join(temporaryRoot, "base-world.json"),
    WORLD_ADMIN_PATH: adminPath, WORLD_BASE_REGION_PATH: path.join(temporaryRoot, "base-regions"), WORLD_ADMIN_REGION_PATH: path.join(temporaryRoot, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(temporaryRoot, "gameplay-regions"), INVENTORY_PATH: path.join(temporaryRoot, "players"),
    GUEST_IDENTITY_PATH: path.join(temporaryRoot, "guest-identities.json"), ITEM_JOURNAL_PATH: path.join(temporaryRoot, "item-transactions.json"),
    STARTER_ITEMS: "504:1,605:1,606:1,607:1,608:1,2:32,5:2,7:4,1801:2,1101:1,13:2,1802:2",
    SPAWN_X: String(testX), SPAWN_Y: "20", SPAWN_Z: "30", SPAWN_SAFE_RADIUS: "0", LOAD_TEST_MODE: "1", TEST_X: String(testX),
  };
  let server;
  try {
    server = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: { ...environment, FURNACE_TEST_PERSIST_FAILS: "2" }, stdio: ["ignore", "pipe", "pipe"] });
    server.stdout.on("data", data => output.push(data.toString())); server.stderr.on("data", data => output.push(data.toString()));
    await waitForServer(server, port, output); await waitForReadiness(port);
    await runNode("furnace-fault.integration.js", { ...environment, SERVER_URL: `ws://127.0.0.1:${port}`, FURNACE_FAULT_SCENARIO: "quarantine" });
    await stopServer(server); server = undefined;
    server = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
    server.stdout.on("data", data => output.push(data.toString())); server.stderr.on("data", data => output.push(data.toString()));
    await waitForServer(server, port, output); await waitForReadiness(port);
    await runNode("furnace-open.integration.js", { ...environment, SERVER_URL: `ws://127.0.0.1:${port}` });
    const journal = JSON.parse(await require("node:fs/promises").readFile(environment.ITEM_JOURNAL_PATH, "utf8"));
    if (journal.transactions.length !== 0) throw new Error("restart left unresolved furnace journal entries");
  } finally { if (server !== undefined) await stopServer(server); await rm(temporaryRoot, { recursive: true, force: true }); }
}

async function runStartupRecoveryFailureIntegration() {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "minecraft-furnace-startup-failure-"));
  const port = await reservePort(), output = [], testX = 74;
  const adminPath = path.join(temporaryRoot, "admin-world.json"), journalPath = path.join(temporaryRoot, "item-transactions.json");
  await writeFile(adminPath, JSON.stringify({ version: 1, revision: 1, blocks: { [`${testX},20,27`]: 15 } }));
  await writeFile(journalPath, JSON.stringify({ version: 2, nextSequence: 2, transactions: [{ id: "startup-failure", sequence: 1, kind: "furnace", playerId: "recovery-player", createdAt: 1,
    payload: { state: { inventory: { revision: 1, selectedHotbarSlot: 0, slots: [] }, equipment: [], equipmentRevision: 0,
      transform: { clientTick: 0, x: testX, y: 20, z: 30, velocityX: 0, velocityY: 0, velocityZ: 0, yaw: 0, pitch: 0, flags: 0 }, health: 20, lifeState: "alive" },
      position: { x: testX, y: 20, z: 27 }, furnace: { revision: 1, selectedHotbarSlot: 0, slots: [{ itemId: 13, count: 1 }, { itemId: 0, count: 0 }, { itemId: 0, count: 0 }] },
      processing: { burnRemainingMs: 0, burnTotalMs: 0, cookProgressMs: 0, cookTotalMs: 0, activeRecipeKey: "", lastUpdatedAtMs: 0 } } }] }));
  const environment = { ...process.env, PORT: String(port), WORLD_PATH: path.join(temporaryRoot, "world.json"), WORLD_BASE_PATH: path.join(temporaryRoot, "base-world.json"), WORLD_ADMIN_PATH: adminPath,
    WORLD_BASE_REGION_PATH: path.join(temporaryRoot, "base-regions"), WORLD_ADMIN_REGION_PATH: path.join(temporaryRoot, "admin-regions"), WORLD_GAMEPLAY_REGION_PATH: path.join(temporaryRoot, "gameplay-regions"),
    INVENTORY_PATH: path.join(temporaryRoot, "players"), GUEST_IDENTITY_PATH: path.join(temporaryRoot, "guest-identities.json"), ITEM_JOURNAL_PATH: journalPath, FURNACE_TEST_STARTUP_RECOVERY_FAILS: "1" };
  const server = spawn(process.execPath, [path.join(root, "dist", "index.js")], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
  server.stdout.on("data", data => output.push(data.toString())); server.stderr.on("data", data => output.push(data.toString()));
  try {
    await waitForServer(server, port, output);
    await new Promise(resolve => setTimeout(resolve, 100));
    if (await requestStatus(port, "/internal/readyz") !== 503) throw new Error("server became ready with unresolved startup furnace recovery");
    console.log("Furnace startup recovery failure remains fail-closed: OK");
  } finally { await stopServer(server); await rm(temporaryRoot, { recursive: true, force: true }); }
}

(async () => {
  // Every test that needs an empty fixture world opts in explicitly. Production
  // startup remains fail-closed unless SURVIVAL_WORLD_REQUIRED is disabled.
  process.env.SURVIVAL_WORLD_REQUIRED = "0";
  const integrationOnly = process.argv.includes("--integration-only");
  const basicIntegrationOnly = process.argv.includes("--basic-integration-only");
  const furnaceFaultOnly = process.argv.includes("--furnace-fault-only");
  if (!integrationOnly && !basicIntegrationOnly && !furnaceFaultOnly) {
    for (const test of unitTests) await runNode(test);
  }
  if (!furnaceFaultOnly) await runIntegrationTest();
  if (!furnaceFaultOnly) await runNode("claim.integration.js");
  if (!furnaceFaultOnly) await runNode("meteor.integration.js");
  if (!basicIntegrationOnly) {
    await runFurnaceFaultIntegration("delay", 0, 350);
    await runFurnaceFaultIntegration("recover", 1);
    await runFurnaceFaultIntegration("quarantine", 2);
    await runFurnaceRestartRecoveryIntegration();
    await runStartupRecoveryFailureIntegration();
  }
  console.log(integrationOnly || basicIntegrationOnly ? "Server integration test passed" : "All server tests passed");
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
