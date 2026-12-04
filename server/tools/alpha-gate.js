const { spawn } = require("node:child_process");
const { cp, mkdtemp, rm } = require("node:fs/promises");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const durationSeconds = Math.max(1, Number.parseInt(process.env.LOAD_DURATION_SECONDS ?? "10", 10));
const profiles = [1, 20, 50, 100, 200].flatMap(clients => [
  { scenario: "movement-distributed", clients },
  { scenario: "movement-dense", clients },
]);

function reservePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once("error", reject);
    probe.listen(0, "127.0.0.1", () => {
      const address = probe.address();
      probe.close(error => error ? reject(error) : resolve(address.port));
    });
  });
}

function runNode(script, args, environment) {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, [path.join(root, script), ...args], { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] });
    let output = "";
    child.stdout.on("data", data => output += data);
    child.stderr.on("data", data => output += data);
    child.once("error", reject);
    child.once("exit", code => code === 0 ? resolve(output) : reject(new Error(`${script} failed (${code})\n${output}`)));
  });
}

function startServer(port, environment, metricLines) {
  const child = spawn(process.execPath, [path.join(root, "dist", "index.js")], {
    cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"],
  });
  let output = "";
  child.stdout.on("data", data => {
    const text = data.toString(); output += text;
    for (const line of text.split(/\r?\n/)) {
      try {
        const metric = JSON.parse(line);
        if (metric.metric === "server") metricLines.push(metric);
      } catch { /* Non-JSON gameplay logs are not metrics. */ }
    }
  });
  child.stderr.on("data", data => output += data);
  return new Promise((resolve, reject) => {
    const deadline = Date.now() + 10_000;
    const fail = error => { child.kill("SIGTERM"); reject(error); };
    const poll = async () => {
      if (child.exitCode !== null || child.signalCode !== null)
        return reject(new Error(`Server exited before startup (${child.exitCode ?? child.signalCode})\n${output}`));
      try {
        const response = await fetch(`http://127.0.0.1:${port}/internal/readyz`);
        if (response.ok) return resolve(child);
      } catch { /* The server may not be listening yet. */ }
      if (Date.now() >= deadline) return fail(new Error(`Server did not become ready on ${port}\n${output}`));
      setTimeout(poll, 100);
    };
    void poll();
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

(async () => {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), "minecraft-alpha-gate-"));
  const dataPath = path.join(temporaryRoot, "data");
  const backupPath = path.join(temporaryRoot, "backup");
  const statePath = path.join(temporaryRoot, "recovery-client.json");
  const port = await reservePort();
  const environment = {
    ...process.env,
    PORT: String(port),
    LOAD_TEST_MODE: "1",
    // This harness owns a disposable synthetic world. Production remains
    // fail-closed and still requires an imported base world package.
    SURVIVAL_WORLD_REQUIRED: "0",
    // Container deploys inherit production transport/session settings. The
    // synthetic clients intentionally exercise the legacy local guest path.
    SESSION_TICKET_REQUIRED: "0",
    ENABLE_SERVER_METRICS: "1",
    SPAWN_X: "800",
    SPAWN_Y: "100",
    SPAWN_Z: "800",
    SPAWN_SAFE_RADIUS: "0",
    WORLD_PATH: path.join(dataPath, "world.json"),
    WORLD_BASE_PATH: path.join(dataPath, "base-world.json"),
    INVENTORY_PATH: path.join(dataPath, "players"),
    PLAYER_STATE_PATH: path.join(dataPath, "player-states"),
    GUEST_IDENTITY_PATH: path.join(dataPath, "guest-identities.json"),
    DROP_PATH: path.join(dataPath, "drops.json"),
    WORLD_BASE_REGION_PATH: path.join(dataPath, "base-regions"),
    WORLD_ADMIN_REGION_PATH: path.join(dataPath, "admin-regions"),
    WORLD_GAMEPLAY_REGION_PATH: path.join(dataPath, "gameplay-regions"),
    WORLD_DISPLAYS_PATH: path.join(dataPath, "world-displays.json"),
    WORLD_ZONES_PATH: path.join(dataPath, "world-zones.json"),
    AUTO_MINES_PATH: path.join(dataPath, "auto-mines.json"),
    AUTO_MINES_STATE_PATH: path.join(dataPath, "auto-mines-state.json"),
    CONTROL_PLANE_URL: "",
    CONTROL_PLANE_GAME_SERVICE_TOKEN: "",
    CONTROL_PLANE_ANALYTICS_OUTBOX_PATH: path.join(dataPath, "central-analytics-outbox.json"),
  };
  const metrics = [];
  const results = [];
  let server;
  try {
    server = await startServer(port, environment, metrics);
    const serverUrl = `ws://127.0.0.1:${port}`;
    await runNode("tools/recovery-client.js", [`--url=${serverUrl}`, `--state=${statePath}`], environment);
    for (const profile of profiles) {
      const output = await runNode("tools/load-test.js", [profile.scenario, String(profile.clients), String(durationSeconds)], {
        ...environment, SERVER_URL: serverUrl,
      });
      const result = JSON.parse(output);
      if (result.clients !== profile.clients || result.connectSeconds < 0 || !Number.isFinite(result.receivedMbps))
        throw new Error(`Invalid load result for ${profile.scenario}/${profile.clients}: ${output}`);
      results.push(result);
    }
    await stopServer(server); server = undefined;
    await cp(dataPath, backupPath, { recursive: true });
    await rm(dataPath, { recursive: true, force: true });
    await cp(backupPath, dataPath, { recursive: true });
    server = await startServer(port, environment, metrics);
    await runNode("tools/recovery-client.js", [`--url=${serverUrl}`, `--state=${statePath}`, "--verify"], environment);
    await stopServer(server); server = undefined;
    const metricSummary = {
      samples: metrics.length,
      acceptedTransforms: metrics.reduce((total, metric) => total + (metric.acceptedTransforms ?? 0), 0),
      rejectedTransforms: metrics.reduce((total, metric) => total + (metric.rejectedTransforms ?? 0), 0),
      maximumEventLoopP95Ms: Math.max(0, ...metrics.map(metric => metric.eventLoopP95Ms ?? 0)),
      maximumNetworkTickMs: Math.max(0, ...metrics.map(metric => metric.networkTickMaxMs ?? 0)),
      maximumPlayerSaveMs: Math.max(0, ...metrics.map(metric => metric.playerSaveMaxMs ?? 0)),
      playerSaveFailures: metrics.reduce((total, metric) => total + (metric.playerSaveFailures ?? 0), 0),
    };
    if (metricSummary.rejectedTransforms !== 0)
      throw new Error(`Load bots produced ${metricSummary.rejectedTransforms} rejected transforms`);
    if (metricSummary.playerSaveFailures !== 0)
      throw new Error(`Load test observed ${metricSummary.playerSaveFailures} player-save failures`);
    console.log(JSON.stringify({
      gate: "passed",
      durationSeconds,
      profiles: results,
      metrics: metricSummary,
      recovery: "graceful shutdown, backup copy, restore and authenticated position reload passed",
    }, null, 2));
  } finally {
    if (server !== undefined) await stopServer(server);
    await rm(temporaryRoot, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
