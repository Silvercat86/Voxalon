const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { createServer } = require("node:http");
const { appendFile, mkdtemp, rm } = require("node:fs/promises");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { ClientAnalyticsStore, InvalidClientAnalyticsError, parseClientAnalyticsBatch } = require("../dist/client-analytics");
const { readClientAnalyticsReport } = require("../tools/client-analytics-report");
const { CentralAnalyticsEmitter } = require("../dist/central-analytics-emitter");
const { readGameAnalyticsReport } = require("../tools/game-analytics-report");
const { ClientAnalyticsForwarder } = require("../dist/client-analytics-forwarder");
const { parseArchivedClientEvents } = require("../dist/control-plane/client-analytics");

(async () => {
  const directory = await mkdtemp(join(tmpdir(), "voxalon-client-analytics-"));
  try {
    const now = new Date().toISOString();
    const launchId = randomUUID(), attemptId = randomUUID();
    const event = (name, detail = "") => ({ eventId: randomUUID(), name, occurredAt: now,
      detail, launchId, attemptId });
    const raw = { installationId: randomUUID(), clientBuild: "0.1.0", platform: "yandex-games",
      deviceType: "desktop", language: "ru", events: [event("client_loaded"), event("play_clicked")] };
    const batch = parseClientAnalyticsBatch(raw);
    assert.throws(() => parseClientAnalyticsBatch({ ...raw, events: [event("inventory_grant")] }), InvalidClientAnalyticsError);
    assert.throws(() => parseClientAnalyticsBatch(null), InvalidClientAnalyticsError);
    assert.throws(() => parseClientAnalyticsBatch({ ...raw, installationId: "not-a-uuid" }), InvalidClientAnalyticsError);
    assert.throws(() => parseClientAnalyticsBatch({ ...raw, events: [{ ...event("play_clicked"), attemptId: "bad" }] }), InvalidClientAnalyticsError);
    assert.equal(parseClientAnalyticsBatch({ ...raw, events: [{ ...event("client_loaded"), launchId: "", attemptId: "" }] })
      .events[0].launchId, undefined, "events saved before the new client build remain deliverable");
    const store = new ClientAnalyticsStore(directory, Buffer.from("test-secret"));
    assert.equal(await store.append(batch), 2);
    await store.append(batch); // A retry should not double-count in reports.
    await store.appendSessionLink({ installationId: raw.installationId, launchId, attemptId },
      randomUUID(), "server-1", "local");
    const report = await readClientAnalyticsReport(directory, 1);
    assert.equal(report.events, 3);
    assert.equal(report.uniqueInstallations, 1);
    assert.equal(report.launchFunnel[0].launches, 1);
    assert.equal(report.launchFunnel[1].launches, 1);
    assert.equal(report.attempts, 1);
    assert.equal(report.linkedAccounts, 1);
    assert.equal(report.builds["0.1.0"], 1);
    assert.equal(report.eventCounts.play_clicked, 1);
    const secondAttempt = randomUUID();
    await store.append(parseClientAnalyticsBatch({ ...raw, events: [
      event("directory_request_started"),
      { ...event("directory_request_ok"), attemptId: secondAttempt },
    ] }));
    const splitReport = await readClientAnalyticsReport(directory, 1);
    assert.equal(splitReport.attemptFunnel[0].attempts, 1);
    assert.equal(splitReport.attemptFunnel[1].attempts, 0);
    const received = new Set();
    const server = createServer(async (request, response) => {
      assert.equal(request.headers.authorization, "Bearer test-token");
      const chunks = [];
      for await (const chunk of request) chunks.push(chunk);
      const input = JSON.parse(Buffer.concat(chunks).toString("utf8"));
      const parsed = parseArchivedClientEvents(input.events);
      for (const item of parsed) received.add(item.eventId);
      response.writeHead(202, { "content-type": "application/json" });
      response.end(JSON.stringify({ accepted: parsed.length }));
    });
    await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
    try {
      const forwarder = new ClientAnalyticsForwarder(directory,
        `http://127.0.0.1:${server.address().port}`, "test-token");
      await forwarder.flush();
      const delivered = received.size;
      assert.equal(delivered, 5);
      await forwarder.flush();
      assert.equal(received.size, delivered);
      assert.equal(forwarder.status().failures, 0);
      await appendFile(join(directory, now.slice(0, 10) + ".jsonl"), "{broken\n");
      await assert.rejects(forwarder.flush(), /analytics_forward_invalid_record/,
        "a damaged archive line must be reported with its file and line");
    } finally { await new Promise(resolve => server.close(resolve)); }
    const gameDirectory = join(directory, "game");
    const emitter = new CentralAnalyticsEmitter({ outboxPath: join(directory, "outbox.json"),
      localArchivePath: gameDirectory, maxEvents: 100, flushIntervalMs: 1000, requestTimeoutMs: 1000 });
    const playerId = randomUUID(), connectionId = randomUUID();
    emitter.record("session_join", playerId, connectionId);
    emitter.record("craft", playerId, connectionId, { recipe_id: "test" });
    emitter.record("session_leave", playerId, connectionId);
    await emitter.close();
    const gameplay = await readGameAnalyticsReport(gameDirectory, 1);
    assert.equal(gameplay.sessionsStarted, 1);
    assert.equal(gameplay.sessionsCompleted, 1);
    assert.equal(gameplay.eventCounts.craft, 1);
  } finally { await rm(directory, { recursive: true, force: true }); }
  console.log("client analytics tests passed");
})().catch(error => { console.error(error); process.exitCode = 1; });
