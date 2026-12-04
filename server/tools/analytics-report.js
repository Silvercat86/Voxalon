const { readFileSync } = require("node:fs");
const { Pool } = require("pg");
const { readClientAnalyticsReport } = require("./client-analytics-report");
const { readGameAnalyticsReport } = require("./game-analytics-report");

function fail(message) { console.error(`ERROR: ${message}`); process.exit(1); }
function readEnv(file) {
  const values = {};
  for (const line of readFileSync(file, "utf8").split(/\r?\n/)) {
    const match = /^([A-Za-z_][A-Za-z0-9_]*)=(.*)$/.exec(line);
    if (match) values[match[1]] = match[2];
  }
  return values;
}
const args = process.argv.slice(2);
const envIndex = args.indexOf("--env-file");
if (envIndex >= 0 && !args[envIndex + 1]) fail("Usage: tools/analytics-report.js [--env-file PATH] [--days 30]");
const daysIndex = args.indexOf("--days");
const days = daysIndex < 0 ? 30 : Number.parseInt(args[daysIndex + 1], 10);
if (!Number.isSafeInteger(days) || days < 1 || days > 365) fail("--days must be an integer from 1 to 365");
const env = envIndex >= 0 ? readEnv(args[envIndex + 1]) : process.env;
const databaseUrl = env.CONTROL_PLANE_DATABASE_URL ?? env.CONTROL_PLANE_MIGRATION_DATABASE_URL;

(async () => {
  const clientFunnel = await readClientAnalyticsReport(env.CLIENT_ANALYTICS_PATH || "data/client-analytics", days);
  const localGameplay = await readGameAnalyticsReport(env.GAME_ANALYTICS_ARCHIVE_PATH || "data/game-analytics", days);
  if (!databaseUrl) {
    console.log(JSON.stringify({ days, generatedAt: new Date().toISOString(), clientFunnel,
      gameplay: localGameplay }, null, 2));
    return;
  }
  const pool = new Pool({ connectionString: databaseUrl });
  try {
    const [duration, events, transitions, retention, firstSession, productStages, clientWarehouse] = await Promise.all([
      pool.query(`SELECT mode_id, count(*)::int AS sessions,
        round(avg(extract(epoch FROM (coalesce(ended_at,last_seen_at)-started_at))) / 60.0, 2) AS average_minutes
        FROM sessions.play_sessions WHERE started_at >= current_timestamp - ($1::text || ' days')::interval GROUP BY mode_id ORDER BY mode_id`, [days]),
      pool.query(`SELECT mode_id, event_type, count(*)::int AS events FROM analytics.gameplay_events
        WHERE occurred_at >= current_timestamp - ($1::text || ' days')::interval GROUP BY mode_id,event_type ORDER BY mode_id,event_type`, [days]),
      pool.query(`WITH ordered AS (SELECT account_id, mode_id, started_at, lead(mode_id) OVER (PARTITION BY account_id ORDER BY started_at) AS next_mode
        FROM sessions.play_sessions WHERE started_at >= current_timestamp - ($1::text || ' days')::interval)
        SELECT mode_id AS from_mode, next_mode AS to_mode, count(*)::int AS transitions FROM ordered
        WHERE next_mode IS NOT NULL AND next_mode <> mode_id GROUP BY mode_id,next_mode ORDER BY transitions DESC`, [days]),
      pool.query(`WITH cohorts AS (SELECT account_id, date_trunc('day', min(started_at))::date AS cohort_day FROM sessions.play_sessions GROUP BY account_id),
        activity AS (SELECT DISTINCT account_id, date_trunc('day', started_at)::date AS active_day FROM sessions.play_sessions)
        SELECT cohort_day, count(*)::int AS cohort_size,
          count(*) FILTER (WHERE EXISTS (SELECT 1 FROM activity a WHERE a.account_id=c.account_id AND a.active_day >= c.cohort_day + 1 AND a.active_day < c.cohort_day + 2))::int AS d1,
          count(*) FILTER (WHERE EXISTS (SELECT 1 FROM activity a WHERE a.account_id=c.account_id AND a.active_day >= c.cohort_day + 7 AND a.active_day < c.cohort_day + 8))::int AS d7
        FROM cohorts c WHERE cohort_day >= (current_date - $1::integer) GROUP BY cohort_day ORDER BY cohort_day`, [days]),
      pool.query(`WITH ranked AS (
          SELECT p.*, row_number() OVER (PARTITION BY account_id ORDER BY started_at,play_session_id) AS session_number
          FROM sessions.play_sessions p
        ), firsts AS (
          SELECT p.mode_id,p.account_id,p.started_at,
            min(e.occurred_at) FILTER (WHERE e.event_type='resource_mined') AS mine_at,
            min(e.occurred_at) FILTER (WHERE e.event_type='resource_sold') AS sell_at,
            min(e.occurred_at) FILTER (WHERE e.event_type='region_core_bought') AS core_at,
            min(e.occurred_at) FILTER (WHERE e.event_type='region_created') AS region_at
          FROM ranked p LEFT JOIN analytics.gameplay_events e ON e.play_session_id=p.play_session_id
          WHERE p.session_number=1 AND p.started_at >= current_timestamp - ($1::text || ' days')::interval
          GROUP BY p.mode_id,p.account_id,p.started_at
        ) SELECT mode_id,count(*)::int AS first_sessions,
          count(mine_at)::int AS mined,count(sell_at)::int AS sold,
          count(core_at)::int AS core_bought,count(region_at)::int AS region_created,
          count(*) FILTER (WHERE mine_at IS NOT NULL AND sell_at >= mine_at)::int AS sold_after_mine,
          count(*) FILTER (WHERE mine_at IS NOT NULL AND sell_at >= mine_at AND core_at >= sell_at)::int AS core_after_sell,
          count(*) FILTER (WHERE mine_at IS NOT NULL AND sell_at >= mine_at AND core_at >= sell_at AND region_at >= core_at)::int AS region_after_core,
          round((percentile_cont(.5) WITHIN GROUP (ORDER BY extract(epoch FROM (mine_at-started_at))) FILTER (WHERE mine_at IS NOT NULL))::numeric,1) AS mine_p50_seconds,
          round((percentile_cont(.75) WITHIN GROUP (ORDER BY extract(epoch FROM (mine_at-started_at))) FILTER (WHERE mine_at IS NOT NULL))::numeric,1) AS mine_p75_seconds,
          round((percentile_cont(.9) WITHIN GROUP (ORDER BY extract(epoch FROM (mine_at-started_at))) FILTER (WHERE mine_at IS NOT NULL))::numeric,1) AS mine_p90_seconds,
          round((percentile_cont(.5) WITHIN GROUP (ORDER BY extract(epoch FROM (region_at-started_at))) FILTER (WHERE region_at IS NOT NULL))::numeric,1) AS region_p50_seconds,
          round((percentile_cont(.75) WITHIN GROUP (ORDER BY extract(epoch FROM (region_at-started_at))) FILTER (WHERE region_at IS NOT NULL))::numeric,1) AS region_p75_seconds,
          round((percentile_cont(.9) WITHIN GROUP (ORDER BY extract(epoch FROM (region_at-started_at))) FILTER (WHERE region_at IS NOT NULL))::numeric,1) AS region_p90_seconds
        FROM firsts GROUP BY mode_id ORDER BY mode_id`, [days]),
      pool.query(`SELECT mode_id,event_type,count(*)::int AS events,count(DISTINCT account_id)::int AS players,
          count(DISTINCT play_session_id)::int AS sessions,
          coalesce(sum(CASE WHEN event_type='raid_loot_taken' THEN (payload->>'estimated_value')::numeric ELSE 0 END),0) AS raid_loot_value
        FROM analytics.gameplay_events WHERE occurred_at >= current_timestamp - ($1::text || ' days')::interval
          AND event_type IN ('player_encountered','pvp_engaged','pvp_kill','death','meteor_exposed','meteor_arrived',
            'meteor_chest_opened','meteor_loot_taken','meteor_shard_taken','meteor_shard_sold','meteor_shard_dropped',
            'raid_started','region_breached','breached_container_opened','raid_loot_taken')
        GROUP BY mode_id,event_type ORDER BY mode_id,event_type`, [days]),
      pool.query(`WITH attempts AS (
          SELECT installation, launch_id, attempt_id,
            min(occurred_at) FILTER (WHERE event_name='directory_request_started') AS started_at,
            min(occurred_at) FILTER (WHERE event_name='directory_request_ok') AS directory_at,
            min(occurred_at) FILTER (WHERE event_name='session_ticket_ok') AS ticket_at,
            min(occurred_at) FILTER (WHERE event_name='ws_connected') AS connected_at,
            min(occurred_at) FILTER (WHERE event_name='session_ready') AS ready_at,
            max(account_id::text) FILTER (WHERE source='identity') AS account_id,
            max(server_id) FILTER (WHERE source='identity') AS server_id
          FROM analytics.client_events
          WHERE received_at >= current_timestamp - ($1::text || ' days')::interval AND attempt_id IS NOT NULL
          GROUP BY installation,launch_id,attempt_id
        ) SELECT count(*)::int AS attempts,
          count(*) FILTER (WHERE started_at IS NOT NULL)::int AS directory_started,
          count(*) FILTER (WHERE directory_at >= started_at)::int AS directory_ok,
          count(*) FILTER (WHERE directory_at >= started_at AND ticket_at >= directory_at)::int AS ticket_ok,
          count(*) FILTER (WHERE directory_at >= started_at AND ticket_at >= directory_at
            AND connected_at >= ticket_at)::int AS ws_connected,
          count(*) FILTER (WHERE directory_at >= started_at AND ticket_at >= directory_at
            AND connected_at >= ticket_at AND ready_at >= connected_at)::int AS session_ready,
          count(*) FILTER (WHERE account_id IS NOT NULL)::int AS linked_attempts,
          count(DISTINCT account_id)::int AS linked_accounts,
          count(*) FILTER (WHERE EXISTS (
            SELECT 1 FROM sessions.connection_segments c
            JOIN sessions.play_sessions p ON p.play_session_id=c.play_session_id
            WHERE c.metadata->>'attempt_id'=attempts.attempt_id::text
              AND c.metadata->>'launch_id'=attempts.launch_id::text
              AND c.metadata->>'installation'=attempts.installation
              AND p.account_id::text=attempts.account_id
              AND c.server_id=attempts.server_id
          ))::int AS joined_attempts,
          round((percentile_cont(.5) WITHIN GROUP (ORDER BY extract(epoch FROM (ready_at-started_at)))
            FILTER (WHERE ready_at >= started_at))::numeric,2) AS ready_p50_seconds,
          round((percentile_cont(.95) WITHIN GROUP (ORDER BY extract(epoch FROM (ready_at-started_at)))
            FILTER (WHERE ready_at >= started_at))::numeric,2) AS ready_p95_seconds
        FROM attempts`, [days]),
    ]);
    console.log(JSON.stringify({ days, generatedAt: new Date().toISOString(), durationByMode: duration.rows, gameplayEventsByMode: events.rows, modeTransitions: transitions.rows,
      firstSessionFunnel: firstSession.rows.map(row => ({ ...row, conversion: {
        first_to_mine: row.first_sessions ? row.mined / row.first_sessions : null,
        mine_to_sell: row.mined ? row.sold_after_mine / row.mined : null,
        sell_to_core: row.sold_after_mine ? row.core_after_sell / row.sold_after_mine : null,
        core_to_region: row.core_after_sell ? row.region_after_core / row.core_after_sell : null,
      } })), productStages: productStages.rows,
      clientFunnel, clientWarehouse: clientWarehouse.rows[0], localGameplay,
      quality: { client: clientFunnel.quality || { status: clientFunnel.status },
        serverFields: ["analytics_dropped_events", "analytics_flush_failures"] },
      interpretation: "Counts are descriptive; inspect N before drawing conclusions, especially for retention and stage conversion.",
      retention: retention.rows.map(row => ({ ...row, d1Rate: row.cohort_size === 0 ? 0 : Number(row.d1) / Number(row.cohort_size), d7Rate: row.cohort_size === 0 ? 0 : Number(row.d7) / Number(row.cohort_size) })) }, null, 2));
  } finally { await pool.end(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
