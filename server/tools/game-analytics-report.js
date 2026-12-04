const { createReadStream } = require("node:fs");
const { readdir } = require("node:fs/promises");
const { join } = require("node:path");
const { createInterface } = require("node:readline");

async function readGameAnalyticsReport(directory, days = 30) {
  const since = Date.now() - days * 86_400_000;
  let files;
  try { files = await readdir(directory); }
  catch (error) {
    if (error.code === "ENOENT") return { status: "no_data", days, events: 0 };
    throw error;
  }
  const ids = new Set();
  const players = new Set();
  const sessions = new Map();
  const eventCounts = {};
  const eventPlayers = new Map();
  const eventSessions = new Map();
  const daily = {};
  let invalidLines = 0;
  for (const file of files.filter(name => /^\d{4}-\d{2}-\d{2}\.jsonl$/.test(name)).sort()) {
    const fileDay = Date.parse(file.slice(0, 10) + "T00:00:00Z");
    if (!Number.isFinite(fileDay) || fileDay < since - 86_400_000) continue;
    const reader = createInterface({ input: createReadStream(join(directory, file)), crlfDelay: Infinity });
    for await (const line of reader) {
      let record;
      try { record = JSON.parse(line); }
      catch { invalidLines++; continue; }
      const at = Date.parse(record.occurredAt);
      if (typeof record.eventId !== "string" || typeof record.type !== "string" ||
          typeof record.playerId !== "string" || typeof record.connectionId !== "string" ||
          !Number.isFinite(at) || at < since) { invalidLines++; continue; }
      if (ids.has(record.eventId)) continue;
      ids.add(record.eventId);
      players.add(record.playerId);
      eventCounts[record.type] = (eventCounts[record.type] || 0) + 1;
      if (!eventPlayers.has(record.type)) eventPlayers.set(record.type, new Set());
      if (!eventSessions.has(record.type)) eventSessions.set(record.type, new Set());
      eventPlayers.get(record.type).add(record.playerId);
      eventSessions.get(record.type).add(record.connectionId);
      if (record.type === "session_join") {
        const day = record.occurredAt.slice(0, 10);
        if (!daily[day]) daily[day] = new Set();
        daily[day].add(record.playerId);
        sessions.set(record.connectionId, { joinedAt: at, leftAt: null });
      } else if (record.type === "session_leave") {
        const session = sessions.get(record.connectionId);
        if (session) session.leftAt = at;
      }
    }
  }
  const durations = [...sessions.values()].filter(session => session.leftAt !== null && session.leftAt >= session.joinedAt)
    .map(session => (session.leftAt - session.joinedAt) / 60_000);
  durations.sort((a, b) => a - b);
  const round = value => Math.round(value * 100) / 100;
  return { status: "ok", days, events: ids.size, uniquePlayers: players.size,
    sessionsStarted: eventCounts.session_join || 0, sessionsCompleted: durations.length,
    sessionsWithoutLeave: sessions.size - durations.length,
    averageCompletedSessionMinutes: durations.length
      ? round(durations.reduce((sum, value) => sum + value, 0) / durations.length) : null,
    completedSessionMinutes: { count: durations.length,
      p50: durations.length ? round(durations[Math.ceil(durations.length * .5) - 1]) : null,
      p95: durations.length ? round(durations[Math.ceil(durations.length * .95) - 1]) : null },
    eventCounts, uniquePlayersByEvent: Object.fromEntries([...eventPlayers].map(([event, values]) => [event, values.size])),
    sessionsByEvent: Object.fromEntries([...eventSessions].map(([event, values]) => [event, values.size])),
    dailyActivePlayers: Object.entries(daily).sort()
      .map(([date, value]) => ({ date, players: value.size })), invalidLines };
}

module.exports = { readGameAnalyticsReport };

if (require.main === module) {
  const args = process.argv.slice(2);
  const daysIndex = args.indexOf("--days");
  const days = daysIndex < 0 ? 30 : Number(args[daysIndex + 1]);
  const directoryIndex = args.indexOf("--dir");
  const directory = directoryIndex < 0 ? process.env.GAME_ANALYTICS_ARCHIVE_PATH || "data/game-analytics" : args[directoryIndex + 1];
  if (!Number.isSafeInteger(days) || days < 1 || days > 365 || !directory) {
    console.error("Usage: game-analytics-report.js [--days 30] [--dir PATH]"); process.exit(1);
  }
  readGameAnalyticsReport(directory, days).then(report => console.log(JSON.stringify(report, null, 2)))
    .catch(error => { console.error(error); process.exitCode = 1; });
}
