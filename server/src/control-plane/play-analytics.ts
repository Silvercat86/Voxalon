import { randomUUID } from "node:crypto";
import { Pool, PoolClient } from "pg";

export type AnalyticsEventType = string;
export interface PlayAnalyticsEvent {
  eventId: string;
  type: AnalyticsEventType;
  playerId: string;
  connectionId: string;
  occurredAt: string;
  payload?: Record<string, string | number | boolean>;
}
export interface AnalyticsServicePrincipal { serviceId: string; serverId: string; role: "game-server"; }

const sessionEventTypes = new Set(["session_join", "session_heartbeat", "session_leave"]);

export class PlayAnalyticsStore {
  constructor(private readonly pool: Pool, private readonly reconnectGraceSeconds: number) {}

  async ingest(principal: AnalyticsServicePrincipal, events: readonly PlayAnalyticsEvent[]): Promise<{ accepted: number; duplicate: number }> {
    const client = await this.pool.connect();
    let accepted = 0; let duplicate = 0;
    try {
      await client.query("BEGIN");
      for (const event of events) {
        const result = await client.query(
          `INSERT INTO analytics.ingested_events(event_id, service_id) VALUES ($1,$2)
           ON CONFLICT (event_id) DO NOTHING RETURNING event_id`,
          [event.eventId, principal.serviceId],
        );
        if (result.rows.length === 0) { duplicate += 1; continue; }
        await this.apply(client, principal, event);
        accepted += 1;
      }
      await client.query("COMMIT");
      return { accepted, duplicate };
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }

  async closeExpiredSessions(): Promise<number> {
    const result = await this.pool.query(
      `UPDATE sessions.play_sessions SET ended_at=current_timestamp, end_reason='timeout'
       WHERE ended_at IS NULL AND last_seen_at < current_timestamp - ($1::text || ' seconds')::interval`,
      [this.reconnectGraceSeconds],
    );
    return result.rowCount ?? 0;
  }

  private async apply(client: PoolClient, principal: AnalyticsServicePrincipal, event: PlayAnalyticsEvent): Promise<void> {
    const server = await client.query<{ mode_id: string }>(
      "SELECT mode_id FROM registry.servers WHERE server_id=$1 AND status='active'", [principal.serverId],
    );
    if (server.rows.length !== 1) throw new Error("analytics_server_unavailable");
    const modeId = server.rows[0].mode_id;
    const at = new Date(event.occurredAt);
    if (Number.isNaN(at.getTime())) throw new Error("analytics_invalid_timestamp");
    if (event.type === "session_join") {
      // Analytics is written only after the game server accepted a signed game ticket.
      // An outbox can nevertheless contain legacy local player IDs from before C1 was
      // enabled or from before an operator restored the central database. Create an
      // account row without issuing a credential or linking an identity, so that this
      // trusted server-side telemetry can be recovered without a poisoned FIFO queue.
      // A later, cryptographically verified legacy credential still creates the actual
      // `legacy_signed` identity through AccountStore.migrateLegacyAccount.
      await client.query(
        "INSERT INTO identity.accounts(account_id,status) VALUES ($1,'active') ON CONFLICT (account_id) DO NOTHING",
        [event.playerId],
      );
      const current = await client.query<{ play_session_id: string }>(
        `SELECT play_session_id FROM sessions.play_sessions
          WHERE account_id=$1 AND mode_id=$2 AND ended_at IS NULL
            AND last_seen_at >= $3::timestamptz - ($4::text || ' seconds')::interval
          ORDER BY last_seen_at DESC LIMIT 1 FOR UPDATE`,
        [event.playerId, modeId, at.toISOString(), this.reconnectGraceSeconds],
      );
      let playSessionId = current.rows[0]?.play_session_id;
      if (!playSessionId) {
        await client.query(
          "UPDATE sessions.play_sessions SET ended_at=$2, end_reason='mode_transition' WHERE account_id=$1 AND ended_at IS NULL",
          [event.playerId, at.toISOString()],
        );
        playSessionId = randomUUID();
        await client.query(
          `INSERT INTO sessions.play_sessions(play_session_id,account_id,mode_id,first_server_id,started_at,last_seen_at)
           VALUES ($1,$2,$3,$4,$5,$5)`, [playSessionId, event.playerId, modeId, principal.serverId, at.toISOString()],
        );
      } else {
        await client.query("UPDATE sessions.play_sessions SET last_seen_at=GREATEST(last_seen_at,$2) WHERE play_session_id=$1", [playSessionId, at.toISOString()]);
      }
      await client.query(
        `INSERT INTO sessions.connection_segments(connection_id,play_session_id,server_id,connected_at,last_heartbeat_at,metadata)
         VALUES ($1,$2,$3,$4,$4,$5::jsonb) ON CONFLICT (connection_id) DO NOTHING`,
        [event.connectionId, playSessionId, principal.serverId, at.toISOString(), JSON.stringify(event.payload ?? {})],
      );
      return;
    }
    const linked = await client.query<{ play_session_id: string }>(
      `SELECT c.play_session_id FROM sessions.connection_segments AS c
        JOIN sessions.play_sessions AS p ON p.play_session_id=c.play_session_id
       WHERE c.connection_id=$1 AND c.server_id=$2 AND p.account_id=$3 FOR UPDATE`,
      [event.connectionId, principal.serverId, event.playerId],
    );
    // A WebSocket can close while its join handshake is still being rejected or
    // superseded. Its leave/heartbeat has no central segment to update. Treat
    // that authenticated, stale telemetry as a no-op so one orphan cannot
    // permanently block the durable outbox behind it.
    if (linked.rows.length !== 1) return;
    const playSessionId = linked.rows[0].play_session_id;
    await client.query("UPDATE sessions.connection_segments SET last_heartbeat_at=GREATEST(last_heartbeat_at,$2) WHERE connection_id=$1", [event.connectionId, at.toISOString()]);
    await client.query("UPDATE sessions.play_sessions SET last_seen_at=GREATEST(last_seen_at,$2) WHERE play_session_id=$1", [playSessionId, at.toISOString()]);
    if (event.type === "session_leave") {
      await client.query(
        "UPDATE sessions.connection_segments SET disconnected_at=COALESCE(disconnected_at,$2), end_reason='disconnect' WHERE connection_id=$1",
        [event.connectionId, at.toISOString()],
      );
      return;
    }
    if (!sessionEventTypes.has(event.type)) {
      await client.query(
        `INSERT INTO analytics.gameplay_events(event_id,play_session_id,account_id,server_id,mode_id,event_type,occurred_at,payload)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8::jsonb)`,
        [event.eventId, playSessionId, event.playerId, principal.serverId, modeId, event.type, at.toISOString(), JSON.stringify(event.payload ?? {})],
      );
    }
  }
}
