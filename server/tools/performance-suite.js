// Isolated end-to-end capacity sweep. Never points at the persistent local game.
const { spawn } = require("node:child_process");
const { mkdtemp, rm, writeFile } = require("node:fs/promises");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const allCounts = [1, 20, 50, 100, 200];
const allScenarios = ["movement-distributed", "movement-dense", "placements-distributed",
  "placements-dense", "drops-distributed", "drops-dense"];
const counts = process.env.PERF_COUNTS ? process.env.PERF_COUNTS.split(",").map(Number) : allCounts;
const scenarios = process.env.PERF_SCENARIOS ? process.env.PERF_SCENARIOS.split(",") : allScenarios;
const durationSeconds = Number(process.env.PERF_DURATION_SECONDS ?? 10);
const outputPath = process.env.PERF_OUTPUT_PATH;
if (!Number.isInteger(durationSeconds) || durationSeconds < 3 || durationSeconds > 300)
  throw new Error("PERF_DURATION_SECONDS must be 3..300");
if (counts.length === 0 || counts.some(count => !Number.isInteger(count) || count < 1 || count > 200) ||
    scenarios.length === 0 || scenarios.some(scenario => !allScenarios.includes(scenario)))
  throw new Error("PERF_COUNTS or PERF_SCENARIOS contains an unsupported profile");

function reservePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once("error", reject);
    probe.listen(0, "127.0.0.1", () => {
      const port = probe.address().port;
      probe.close(error => error ? reject(error) : resolve(port));
    });
  });
}

function startServer(environment) {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, [path.join(root, "dist", "index.js")], {
      cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"],
    });
    const metrics = [];
    let stdout = "", stderr = "", ready = false;
    const timeout = setTimeout(() => {
      child.kill(); reject(new Error(`Isolated server startup timeout: ${stderr.slice(-2000)}`));
    }, 30_000);
    child.stdout.on("data", chunk => {
      stdout += chunk.toString();
      let boundary;
      while ((boundary = stdout.indexOf("\n")) >= 0) {
        const line = stdout.slice(0, boundary).trim(); stdout = stdout.slice(boundary + 1);
        if (line.includes("WebSocket server listening") && !ready) {
          ready = true; clearTimeout(timeout); resolve({ child, metrics, getStderr: () => stderr });
        }
        try { const value = JSON.parse(line); if (value.metric === "server") metrics.push({ ...value, capturedAt: Date.now() }); }
        catch { /* Startup and gameplay logs are not metrics. */ }
      }
    });
    child.stderr.on("data", chunk => { stderr += chunk.toString(); });
    child.once("exit", code => {
      clearTimeout(timeout);
      if (!ready) reject(new Error(`Isolated server exited ${code}: ${stderr.slice(-2000)}`));
    });
  });
}

function runClient(scenario, clients, environment) {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath,
      [path.join(root, "tools", "load-test.js"), scenario, String(clients), String(durationSeconds)],
      { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
    let stdout = "", stderr = "";
    child.stdout.on("data", chunk => { stdout += chunk.toString(); });
    child.stderr.on("data", chunk => { stderr += chunk.toString(); });
    child.once("error", reject);
    child.once("exit", code => {
      if (code !== 0) { reject(new Error(`Client ${scenario}/${clients} exited ${code}: ${stderr.slice(-2000)}`)); return; }
      try { resolve(JSON.parse(stdout)); }
      catch (error) { reject(new Error(`Invalid client output: ${stdout.slice(-2000)}\n${error}`)); }
    });
  });
}

function stopServer(child) {
  if (child.exitCode !== null || child.signalCode !== null) return Promise.resolve();
  return new Promise(resolve => {
    const force = setTimeout(() => child.kill("SIGKILL"), 10_000);
    child.once("exit", () => { clearTimeout(force); resolve(); });
    child.kill("SIGTERM");
  });
}

function summary(metrics) {
  const max = key => Math.max(0, ...metrics.map(metric => Number(metric[key]) || 0));
  const sum = key => metrics.reduce((total, metric) => total + (Number(metric[key]) || 0), 0);
  const median = key => {
    const values = metrics.map(metric => Number(metric[key]) || 0).sort((a, b) => a - b);
    return values.length ? values[Math.floor(values.length / 2)] : 0;
  };
  return {
    samples: metrics.length,
    peakSessions: max("sessions"), peakCpuPercent: max("cpuPercent"),
    medianCpuPercent: median("cpuPercent"), peakRssMb: max("rssMb"),
    peakEventLoopP95Ms: max("eventLoopP95Ms"), peakEventLoopMaxMs: max("eventLoopMaxMs"),
    peakNetworkTickMs: max("networkTickMaxMs"), peakNetworkTickAverageMs: max("networkTickAverageMs"),
    peakDrops: max("activeDrops"), statesSent: sum("statesSent"),
    dropSpawnCount: sum("dropSpawnCount"), dropSpawnTotalMs: sum("dropSpawnTotalMs"),
    dropSpawnMaxMs: max("dropSpawnMaxMs"),
    dropMotionTickCount: sum("dropMotionTickCount"), dropMotionTickTotalMs: sum("dropMotionTickTotalMs"),
    dropMotionTickMaxMs: max("dropMotionTickMaxMs"),
    dropPhysicsTotalMs: sum("dropPhysicsTotalMs"), dropPhysicsMaxMs: max("dropPhysicsMaxMs"),
    dropMotionFanoutTotalMs: sum("dropMotionFanoutTotalMs"),
    dropMotionFanoutMaxMs: max("dropMotionFanoutMaxMs"),
    dropPickupScanCount: sum("dropPickupScanCount"),
    dropPickupScanTotalMs: sum("dropPickupScanTotalMs"),
    dropPickupScanMaxMs: max("dropPickupScanMaxMs"),
    dropVisibilityScanCount: sum("dropVisibilityScanCount"),
    dropVisibilityScanTotalMs: sum("dropVisibilityScanTotalMs"),
    dropVisibilityScanMaxMs: max("dropVisibilityScanMaxMs"),
    blockChangesSent: sum("blockChangesSent"), acceptedTransforms: sum("acceptedTransforms"),
    rejectedTransforms: sum("rejectedTransforms"), actionRejections: sum("actionRejections"),
    backpressureSkips: sum("backpressureSkips"), budgetExhaustions: sum("budgetExhaustions"),
    playerSaveFailures: sum("playerSaveFailures"),
  };
}

(async () => {
  const startedAt = new Date().toISOString();
  const report = {
    startedAt, host: { platform: process.platform, node: process.version,
      cpu: os.cpus()[0]?.model, logicalCpus: os.cpus().length, totalMemoryGb: os.totalmem() / 2 ** 30 },
    method: { counts, scenarios, durationSeconds,
      actionsPerClient: Number(process.env.PERF_ACTIONS_PER_CLIENT ?? 8),
      drainSeconds: Number(process.env.PERF_DRAIN_SECONDS ?? 0), isolatedServerPerProfile: true,
      world: "disposable empty world", measurement: "loopback; server metrics include join and active phases" },
    profiles: [], failures: 0,
  };
  for (const scenario of scenarios) for (const clients of counts) {
    const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "voxalon-perf-"));
    const data = path.join(temporaryRoot, "data");
    const port = await reservePort();
    const environment = {
      ...process.env, PORT: String(port), LOAD_TEST_MODE: "1", SURVIVAL_WORLD_REQUIRED: "0",
      SESSION_TICKET_REQUIRED: "0", ENABLE_SERVER_METRICS: "1", METEOR_ENABLED: "0",
      STARTER_ITEMS: "2:64", SPAWN_SAFE_RADIUS: "0", SERVER_URL: `ws://127.0.0.1:${port}`,
      WORLD_PATH: path.join(data, "world.json"), WORLD_BASE_PATH: path.join(data, "base-world.json"),
      INVENTORY_PATH: path.join(data, "players"), PLAYER_STATE_PATH: path.join(data, "player-states"),
      GUEST_IDENTITY_PATH: path.join(data, "guests.json"), DROP_PATH: path.join(data, "drops.json"),
      ITEM_JOURNAL_PATH: path.join(data, "item-transactions.json"),
      WORLD_BASE_REGION_PATH: path.join(data, "base-regions"),
      WORLD_ADMIN_REGION_PATH: path.join(data, "admin-regions"),
      WORLD_GAMEPLAY_REGION_PATH: path.join(data, "gameplay-regions"),
    };
    let server;
    try {
      server = await startServer(environment);
      const clientStartedAt = Date.now();
      const client = await runClient(scenario, clients, environment);
      const serverMetrics = summary(server.metrics);
      const activeFrom = clientStartedAt + client.connectSeconds * 1000;
      const activeUntil = activeFrom + client.workloadSeconds * 1000;
      const activeMetrics = summary(server.metrics.filter(metric =>
        metric.capturedAt >= activeFrom && metric.capturedAt <= activeUntil));
      if (client.clients !== clients || serverMetrics.peakSessions < clients ||
          serverMetrics.playerSaveFailures > 0 ||
          (scenario.startsWith("drops-") && client.dropRequests > 0 && client.dropChangeBatches === 0))
        throw new Error(`Incomplete profile ${scenario}/${clients}: ${JSON.stringify({client, serverMetrics})}`);
      const requestedActions = scenario.startsWith("drops-") ? client.dropRequests :
        scenario.startsWith("placements-") ? client.placeRequests : 0;
      const acceptedActions = scenario.startsWith("drops-") ? client.dropAccepted :
        scenario.startsWith("placements-") ? client.placeAccepted : 0;
      const profile = { scenario, clients, client, server: serverMetrics, serverWorkload: activeMetrics,
        ...(requestedActions ? { actionCompletion: { requested: requestedActions, accepted: acceptedActions,
          atWorkloadEnd: client.acknowledgedAtWorkloadEnd,
          ratio: acceptedActions / requestedActions } } : {}),
        ...(scenario.startsWith("drops-") ? { approximateDropTickCoverage:
          serverMetrics.dropMotionTickCount / (20 * client.activeSeconds) } : {}) };
      report.profiles.push(profile);
      process.stderr.write(`${scenario}/${clients}: cpu=${serverMetrics.peakCpuPercent.toFixed(1)}% ` +
        `loopP95=${serverMetrics.peakEventLoopP95Ms.toFixed(1)}ms ` +
        `rss=${serverMetrics.peakRssMb.toFixed(1)}MB drops=${serverMetrics.peakDrops}\n`);
    } catch (error) {
      report.failures++;
      report.profiles.push({ scenario, clients, error: String(error),
        server: server ? summary(server.metrics) : undefined });
      process.stderr.write(`${scenario}/${clients}: FAILED ${String(error).slice(0, 300)}\n`);
    } finally {
      if (server) await stopServer(server.child);
      await rm(temporaryRoot, { recursive: true, force: true });
      if (outputPath) await writeFile(outputPath, JSON.stringify(report, null, 2) + "\n");
    }
  }
  report.finishedAt = new Date().toISOString();
  const json = JSON.stringify(report, null, 2) + "\n";
  if (outputPath) await writeFile(outputPath, json);
  process.stdout.write(json);
  if (report.failures > 0) process.exitCode = 1;
})().catch(error => { console.error(error); process.exitCode = 1; });
