const { createReadStream } = require("node:fs");
const { readdir } = require("node:fs/promises");
const { join } = require("node:path");
const { createInterface } = require("node:readline");

const funnelStages = ["directory_request_started", "directory_request_ok", "session_ticket_ok", "ws_connected", "session_ready"];

async function readClientAnalyticsReport(directory, days = 30) {
  const since = Date.now() - days * 86_400_000;
  let files;
  try { files = await readdir(directory); }
  catch (error) {
    if (error.code === "ENOENT") return { status: "no_data", directory, days, events: 0 };
    throw error;
  }
  const eventIds = new Set();
  const installations = new Set();
  const attempts = new Map();
  const launches = new Map();
  const eventCounts = {};
  const failureCodes = {};
  const builds = new Map();
  const devices = new Map();
  const daily = {};
  let rejectedLines = 0;
  for (const file of files.filter(name => /^\d{4}-\d{2}-\d{2}\.jsonl$/.test(name)).sort()) {
    const fileDay = Date.parse(file.slice(0, 10) + "T00:00:00Z");
    if (!Number.isFinite(fileDay) || fileDay < since - 86_400_000) continue;
    const reader = createInterface({ input: createReadStream(join(directory, file)), crlfDelay: Infinity });
    for await (const line of reader) {
      let record;
      try { record = JSON.parse(line); }
      catch { rejectedLines++; continue; }
      const at = Date.parse(record.receivedAt);
      if (typeof record.eventId !== "string" || typeof record.installation !== "string" ||
          typeof record.name !== "string" || !Number.isFinite(at) || at < since) {
        rejectedLines++; continue;
      }
      if (eventIds.has(record.eventId)) continue;
      eventIds.add(record.eventId);
      if (record.source === "identity" && record.name === "identity_session_issued") {
        if (record.launchId && record.attemptId && record.accountId) {
          const key = `${record.installation}/${record.launchId}/${record.attemptId}`;
          let attempt = attempts.get(key);
          if (!attempt) { attempt = { events: new Map() }; attempts.set(key, attempt); }
          attempt.accountId = record.accountId;
        }
        continue;
      }
      eventCounts[record.name] = (eventCounts[record.name] || 0) + 1;
      if (record.name.endsWith("_failed") && record.detail)
        failureCodes[`${record.name}:${record.detail}`] =
          (failureCodes[`${record.name}:${record.detail}`] || 0) + 1;
      const build = record.clientBuild || "unknown";
      const device = record.deviceType || "unknown";
      if (!builds.has(build)) builds.set(build, new Set());
      if (!devices.has(device)) devices.set(device, new Set());
      builds.get(build).add(record.installation);
      devices.get(device).add(record.installation);
      const day = record.receivedAt.slice(0, 10);
      if (!daily[day]) daily[day] = new Set();
      daily[day].add(record.installation);
      installations.add(record.installation);
      const eventAt = Date.parse(record.occurredAt);
      const sequenceAt = Number.isFinite(eventAt) ? eventAt : at;
      if (record.launchId) {
        const launchKey = `${record.installation}/${record.launchId}`;
        let launch = launches.get(launchKey);
        if (!launch) { launch = new Map(); launches.set(launchKey, launch); }
        if (!launch.has(record.name) || sequenceAt < launch.get(record.name))
          launch.set(record.name, sequenceAt);
      }
      if (record.launchId && record.attemptId) {
        const launchKey = `${record.installation}/${record.launchId}`;
        const key = `${launchKey}/${record.attemptId}`;
        let attempt = attempts.get(key);
        if (!attempt) { attempt = { events: new Map() }; attempts.set(key, attempt); }
        if (!attempt.events.has(record.name) || sequenceAt < attempt.events.get(record.name))
          attempt.events.set(record.name, sequenceAt);
      }
    }
  }
  const funnel = funnelStages.map((name, index) => {
    let count = 0;
    for (const attempt of attempts.values()) {
      const seen = attempt.events;
      let previous = -Infinity;
      let completed = true;
      for (const stage of funnelStages.slice(0, index + 1)) {
        const at = seen.get(stage);
        if (at === undefined || at < previous) { completed = false; break; }
        previous = at;
      }
      if (completed) count++;
    }
    return { stage: name, attempts: count };
  });
  const launchFunnel = ["client_loaded", "play_clicked"].map((stage, index) => ({
    stage, launches: [...launches.values()].filter(events => index === 0
      ? events.has("client_loaded") : events.has("client_loaded") &&
        events.get("play_clicked") >= events.get("client_loaded")).length,
  }));
  const connectionDurations = [];
  const linkedAccounts = new Set();
  let linkedAttempts = 0;
  for (const attempt of attempts.values()) {
    if (attempt.accountId) { linkedAttempts++; linkedAccounts.add(attempt.accountId); }
    const started = attempt.events.get("directory_request_started");
    const ready = attempt.events.get("session_ready");
    if (started !== undefined && ready >= started) connectionDurations.push(ready - started);
  }
  connectionDurations.sort((a, b) => a - b);
  return { status: "ok", days, events: eventIds.size, uniqueInstallations: installations.size,
    launches: launches.size, attempts: attempts.size, linkedAttempts, linkedAccounts: linkedAccounts.size,
    eventCounts, failureCodes, launchFunnel: launchFunnel.map((row, index) => ({ ...row,
      conversionFromPrevious: index === 0 || !launchFunnel[index - 1].launches ? null
        : row.launches / launchFunnel[index - 1].launches })),
    attemptFunnel: funnel.map((row, index) => ({ ...row,
      conversionFromPrevious: index === 0 || !funnel[index - 1].attempts ? null
        : row.attempts / funnel[index - 1].attempts })),
    connectionDuration: { count: connectionDurations.length,
      p50Ms: connectionDurations.length ? connectionDurations[Math.ceil(connectionDurations.length * .5) - 1] : null,
      p95Ms: connectionDurations.length ? connectionDurations[Math.ceil(connectionDurations.length * .95) - 1] : null },
    dailyActiveInstallations: Object.entries(daily).sort().map(([date, value]) => ({ date, installations: value.size })),
    builds: Object.fromEntries([...builds].map(([key, set]) => [key, set.size])),
    devices: Object.fromEntries([...devices].map(([key, set]) => [key, set.size])),
    quality: { directoryFailures: eventCounts.directory_request_failed || 0,
      ticketFailures: eventCounts.session_ticket_failed || 0,
      connectionFailures: eventCounts.connection_failed || 0,
      connectionLosses: eventCounts.connection_lost || 0,
      fatalClientErrors: eventCounts.fatal_client_error || 0 },
    advertising: { offers: eventCounts.ad_offer_received || 0, starts: eventCounts.ad_started || 0,
      completed: eventCounts.ad_completed || 0, failed: eventCounts.ad_failed || 0,
      unavailable: eventCounts.ad_unavailable || 0,
      offlineRequests: eventCounts.ad_offline_requested || 0,
      offlineAccepted: eventCounts.ad_offline_accepted || 0,
      offlineFailed: eventCounts.ad_offline_failed || 0 }, rejectedLines,
    note: "Client events and installation IDs are untrusted; linkedAccounts are stamped by Identity Service." };
}

module.exports = { readClientAnalyticsReport };

if (require.main === module) {
  const args = process.argv.slice(2);
  const daysIndex = args.indexOf("--days");
  const days = daysIndex < 0 ? 30 : Number(args[daysIndex + 1]);
  const directoryIndex = args.indexOf("--dir");
  const directory = directoryIndex < 0 ? process.env.CLIENT_ANALYTICS_PATH || "data/client-analytics" : args[directoryIndex + 1];
  if (!Number.isSafeInteger(days) || days < 1 || days > 365 || !directory) {
    console.error("Usage: client-analytics-report.js [--days 30] [--dir PATH]"); process.exit(1);
  }
  readClientAnalyticsReport(directory, days).then(report => console.log(JSON.stringify(report, null, 2)))
    .catch(error => { console.error(error); process.exitCode = 1; });
}
