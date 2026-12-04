const assert = require("node:assert/strict");
const { createServer } = require("node:http");
const { mkdtemp, readFile, rm } = require("node:fs/promises");
const os = require("node:os");
const path = require("node:path");
const { CentralAnalyticsEmitter } = require("../dist/central-analytics-emitter");

(async () => {
  const temporary = await mkdtemp(path.join(os.tmpdir(), "voxalon-analytics-outbox-"));
  const outbox = path.join(temporary, "outbox.json");
  let online = false; let received = []; let batches = 0;
  const server = createServer(async (request, response) => {
    let body = ""; for await (const part of request) body += part;
    if (!online) { response.writeHead(503).end(); return; }
    const events = JSON.parse(body).events;
    received.push(...events); batches++;
    response.writeHead(202, { "content-type": "application/json" }).end(JSON.stringify({ accepted: events.length, duplicate: 0 }));
  });
  await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
  const port = server.address().port;
  const options = { baseUrl: `http://127.0.0.1:${port}`, serviceToken: "test-game-token", outboxPath: outbox, maxEvents: 2, flushIntervalMs: 60_000, requestTimeoutMs: 500 };
  try {
    const duringOutage = new CentralAnalyticsEmitter(options);
    duringOutage.record("session_join", "11111111-1111-4111-8111-111111111111", "22222222-2222-4222-8222-222222222222",
      { client_build: "0.1.0", server_build: "commit-123", content_version: "1:hash", world_id: "world-a" });
    await new Promise(resolve => setTimeout(resolve, 25));
    await duringOutage.flush();
    const queued = JSON.parse(await readFile(outbox, "utf8"));
    assert.equal(queued.length, 1, "control-plane outage must leave the event in the durable outbox");
    assert.equal(queued[0].payload.client_build, "0.1.0", "build metadata survives disk persistence");
    await duringOutage.close();

    online = true;
    const afterRecovery = new CentralAnalyticsEmitter(options);
    await afterRecovery.flush();
    assert.equal(received.length, 1, "a recovered control plane receives the persisted event");
    assert.equal(received[0].payload.world_id, "world-a", "build metadata reaches ingestion after restart");
    await afterRecovery.close();
    assert.deepEqual(JSON.parse(await readFile(outbox, "utf8")), []);

    // A burst must persist as a batch and drain beyond the former 100-per-cycle ceiling.
    const burstOutbox = path.join(temporary, "burst.json");
    const burstOptions = { ...options, outboxPath: burstOutbox, maxEvents: 500, persistIntervalMs: 20 };
    online = false;
    const burst = new CentralAnalyticsEmitter(burstOptions);
    for (let index = 0; index < 250; index++) burst.record("resource_mined", "player", "connection", { amount: index });
    await new Promise(resolve => setTimeout(resolve, 80));
    assert.equal(JSON.parse(await readFile(burstOutbox, "utf8")).length, 250);
    assert.equal(burst.snapshotMetricsAndReset().analytics_queue_depth, 250);
    await burst.flush();
    assert.equal(burst.snapshotMetricsAndReset().analytics_flush_failures, 1);
    await burst.close();
    const recoveredBurst = new CentralAnalyticsEmitter(burstOptions);
    online = true;
    await recoveredBurst.flush();
    const metrics = recoveredBurst.snapshotMetricsAndReset();
    assert.equal(metrics.successful_flush_events, 250);
    assert.equal(metrics.analytics_queue_depth, 0);
    assert.equal(batches, 4, "one recovered event plus three burst batches");
    assert.equal(received.length, 251);
    await recoveredBurst.close();
    assert.deepEqual(JSON.parse(await readFile(burstOutbox, "utf8")), []);

    const limitOutbox = path.join(temporary, "limit.json");
    const limited = new CentralAnalyticsEmitter({ ...options, outboxPath: limitOutbox });
    for (let index = 0; index < 4; index++) limited.record("craft", "player", "connection", { index });
    await limited.flush();
    const limitedMetrics = limited.snapshotMetricsAndReset();
    assert.equal(limitedMetrics.analytics_dropped_events, 2);
    assert.equal(received.length, 253);
    await limited.close();
  } finally {
    await new Promise(resolve => server.close(resolve));
    await rm(temporary, { recursive: true, force: true });
  }
  console.log("Central analytics durable outbox passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
