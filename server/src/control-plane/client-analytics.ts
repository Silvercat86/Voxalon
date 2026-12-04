import { Pool } from "pg";

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const hash = /^[0-9a-f]{64}$/;
const token = /^[a-zA-Z0-9_.-]{1,96}$/;
const name = /^[a-z][a-z0-9_]{0,63}$/;

export interface ArchivedClientEvent {
  schemaVersion: number;
  source: "client" | "identity";
  eventId: string;
  installation: string;
  name: string;
  occurredAt: string;
  receivedAt: string;
  launchId?: string;
  attemptId?: string;
  accountId?: string;
  serverId?: string;
  clusterId?: string;
  detail?: string;
  clientBuild?: string;
  platform?: string;
  deviceType?: string;
  language?: string;
}

function optionalToken(value: unknown): string | undefined {
  if (value === undefined || value === "") return undefined;
  if (typeof value !== "string" || !token.test(value)) throw new Error("client_analytics_invalid_metadata");
  return value;
}

export function parseArchivedClientEvents(value: unknown): ArchivedClientEvent[] {
  if (!Array.isArray(value) || value.length < 1 || value.length > 100)
    throw new Error("client_analytics_invalid_batch");
  return value.map(raw => {
    if (typeof raw !== "object" || raw === null || Array.isArray(raw))
      throw new Error("client_analytics_invalid_event");
    const event = raw as Record<string, unknown>;
    const source = event.source === undefined ? "client" : event.source;
    const schemaVersion = event.schemaVersion === undefined ? 1 : event.schemaVersion;
    if (source !== "client" && source !== "identity" ||
        !Number.isSafeInteger(schemaVersion) || Number(schemaVersion) < 1 || Number(schemaVersion) > 2 ||
        typeof event.eventId !== "string" || !uuid.test(event.eventId) ||
        typeof event.installation !== "string" || !hash.test(event.installation) ||
        typeof event.name !== "string" || !name.test(event.name) ||
        typeof event.occurredAt !== "string" || !Number.isFinite(Date.parse(event.occurredAt)) ||
        typeof event.receivedAt !== "string" || !Number.isFinite(Date.parse(event.receivedAt)) ||
        event.launchId !== undefined && (typeof event.launchId !== "string" || !uuid.test(event.launchId)) ||
        event.attemptId !== undefined && (typeof event.attemptId !== "string" || !uuid.test(event.attemptId)) ||
        event.accountId !== undefined && (source !== "identity" || typeof event.accountId !== "string" || !uuid.test(event.accountId)))
      throw new Error("client_analytics_invalid_event");
    return { schemaVersion: Number(schemaVersion), source, eventId: event.eventId,
      installation: event.installation, name: event.name,
      occurredAt: new Date(event.occurredAt).toISOString(), receivedAt: new Date(event.receivedAt).toISOString(),
      ...(event.launchId ? { launchId: event.launchId as string } : {}),
      ...(event.attemptId ? { attemptId: event.attemptId as string } : {}),
      ...(event.accountId ? { accountId: event.accountId as string } : {}),
      ...(optionalToken(event.serverId) ? { serverId: event.serverId as string } : {}),
      ...(optionalToken(event.clusterId) ? { clusterId: event.clusterId as string } : {}),
      ...(optionalToken(event.detail) ? { detail: event.detail as string } : {}),
      ...(optionalToken(event.clientBuild) ? { clientBuild: event.clientBuild as string } : {}),
      ...(optionalToken(event.platform) ? { platform: event.platform as string } : {}),
      ...(optionalToken(event.deviceType) ? { deviceType: event.deviceType as string } : {}),
      ...(optionalToken(event.language) ? { language: event.language as string } : {}),
    };
  });
}

export class ClientAnalyticsPgStore {
  constructor(private readonly pool: Pool) {}

  async ingest(events: readonly ArchivedClientEvent[]): Promise<{ accepted: number; duplicate: number }> {
    const client = await this.pool.connect();
    let accepted = 0;
    try {
      await client.query("BEGIN");
      for (const event of events) {
        const result = await client.query(`INSERT INTO analytics.client_events
          (event_id,schema_version,source,installation,launch_id,attempt_id,account_id,server_id,cluster_id,
           event_name,occurred_at,received_at,detail,client_build,platform,device_type,language)
          VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17)
          ON CONFLICT (event_id) DO NOTHING`,
        [event.eventId, event.schemaVersion, event.source, event.installation,
          event.launchId ?? null, event.attemptId ?? null, event.accountId ?? null,
          event.serverId ?? null, event.clusterId ?? null, event.name,
          event.occurredAt, event.receivedAt, event.detail ?? null,
          event.clientBuild ?? null, event.platform ?? null, event.deviceType ?? null, event.language ?? null]);
        accepted += result.rowCount ?? 0;
      }
      await client.query("COMMIT");
      return { accepted, duplicate: events.length - accepted };
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }
}
