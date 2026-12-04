import { createHmac, randomUUID } from "node:crypto";
import { appendFile, mkdir } from "node:fs/promises";
import { join } from "node:path";

const eventNames = new Set([
  "client_loaded", "game_ready", "play_clicked", "directory_request_started", "directory_request_ok",
  "directory_request_failed", "session_ticket_started", "session_ticket_ok", "session_ticket_failed",
  "ws_connect_started", "ws_connected", "session_ready", "connection_failed", "connection_lost",
  "fatal_client_error", "tutorial_started", "tutorial_step_viewed", "tutorial_step_skipped",
  "tutorial_step_completed", "tutorial_skipped_all", "tutorial_completed",
  "ad_offer_received", "ad_started", "ad_completed", "ad_failed", "ad_unavailable",
  "ad_offline_requested", "ad_offline_accepted", "ad_offline_failed",
]);
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const token = /^[a-zA-Z0-9_.-]{1,64}$/;
const optionalUuid = (value: unknown): boolean => value === undefined || value === null ||
  value === "" || typeof value === "string" && uuid.test(value);

export interface ClientAnalyticsEvent {
  eventId: string;
  name: string;
  occurredAt: string;
  detail?: string;
  launchId?: string;
  attemptId?: string;
}
export interface ClientAnalyticsBatch {
  installationId: string;
  clientBuild: string;
  platform: string;
  deviceType: string;
  language: string;
  events: ClientAnalyticsEvent[];
}

export class InvalidClientAnalyticsError extends Error {}

export function parseClientAnalyticsBatch(value: unknown): ClientAnalyticsBatch {
  if (typeof value !== "object" || value === null || Array.isArray(value))
    throw new InvalidClientAnalyticsError("invalid_batch");
  const input = value as Record<string, unknown>;
  const installationId = input.installationId;
  if (typeof installationId !== "string" || !uuid.test(installationId))
    throw new InvalidClientAnalyticsError("invalid_installation_id");
  const metadata = [input.clientBuild, input.platform, input.deviceType, input.language];
  if (metadata.some(value => typeof value !== "string" || !token.test(value)))
    throw new InvalidClientAnalyticsError("invalid_metadata");
  if (!Array.isArray(input.events) || input.events.length < 1 || input.events.length > 16)
    throw new InvalidClientAnalyticsError("invalid_events");
  const now = Date.now();
  const events: ClientAnalyticsEvent[] = input.events.map(value => {
    if (typeof value !== "object" || value === null || Array.isArray(value))
      throw new InvalidClientAnalyticsError("invalid_event");
    const event = value as Record<string, unknown>;
    const at = typeof event.occurredAt === "string" ? Date.parse(event.occurredAt) : NaN;
    if (typeof event.eventId !== "string" || !uuid.test(event.eventId) ||
        typeof event.name !== "string" || !eventNames.has(event.name) ||
        !Number.isFinite(at) || at < now - 30 * 86_400_000 || at > now + 5 * 60_000 ||
        (event.detail !== undefined && (typeof event.detail !== "string" ||
          event.detail !== "" && !token.test(event.detail))) ||
        !optionalUuid(event.launchId) || !optionalUuid(event.attemptId))
      throw new InvalidClientAnalyticsError("invalid_event");
    return { eventId: event.eventId, name: event.name, occurredAt: new Date(at).toISOString(),
      ...(event.detail === undefined ? {} : { detail: event.detail as string }),
      ...(typeof event.launchId === "string" && event.launchId ? { launchId: event.launchId } : {}),
      ...(typeof event.attemptId === "string" && event.attemptId ? { attemptId: event.attemptId } : {}) };
  });
  return { installationId, clientBuild: input.clientBuild as string, platform: input.platform as string,
    deviceType: input.deviceType as string, language: input.language as string, events };
}

export class ClientAnalyticsStore {
  private acceptedEvents = 0;
  private writeFailures = 0;
  private lastWriteFailureAt: string | null = null;
  private lastWriteSuccessAt: string | null = null;
  constructor(private readonly directory: string, private readonly secret: Buffer) {}

  installationHash(installationId: string): string {
    return createHmac("sha256", this.secret).update(installationId).digest("hex");
  }

  status(): { acceptedEvents: number; writeFailures: number;
    lastWriteFailureAt: string | null; lastWriteSuccessAt: string | null } {
    return { acceptedEvents: this.acceptedEvents, writeFailures: this.writeFailures,
      lastWriteFailureAt: this.lastWriteFailureAt, lastWriteSuccessAt: this.lastWriteSuccessAt };
  }

  private async writeLines(receivedAt: string, lines: string[]): Promise<void> {
    try {
      await mkdir(this.directory, { recursive: true, mode: 0o2750 });
      await appendFile(join(this.directory, receivedAt.slice(0, 10) + ".jsonl"),
        lines.join("\n") + "\n", { encoding: "utf8", mode: 0o640 });
      this.acceptedEvents += lines.length;
      this.lastWriteSuccessAt = new Date().toISOString();
    } catch (error) {
      this.writeFailures++;
      this.lastWriteFailureAt = new Date().toISOString();
      throw error;
    }
  }

  async append(batch: ClientAnalyticsBatch): Promise<number> {
    const receivedAt = new Date().toISOString();
    const installation = this.installationHash(batch.installationId);
    const lines = batch.events.map(event => JSON.stringify({
      schemaVersion: 2, source: "client", eventId: event.eventId, installation, name: event.name,
      occurredAt: event.occurredAt, receivedAt,
      ...(event.detail ? { detail: event.detail } : {}), clientBuild: batch.clientBuild,
      platform: batch.platform, deviceType: batch.deviceType, language: batch.language,
      ...(event.launchId ? { launchId: event.launchId } : {}),
      ...(event.attemptId ? { attemptId: event.attemptId } : {}),
    }));
    await this.writeLines(receivedAt, lines);
    return lines.length;
  }

  async appendSessionLink(ids: { installationId: string; launchId: string; attemptId: string },
    accountId: string, serverId: string, clusterId: string): Promise<void> {
    const receivedAt = new Date().toISOString();
    await this.writeLines(receivedAt, [JSON.stringify({ schemaVersion: 2, source: "identity",
      eventId: randomUUID(), name: "identity_session_issued", occurredAt: receivedAt, receivedAt,
      installation: this.installationHash(ids.installationId), launchId: ids.launchId,
      attemptId: ids.attemptId, accountId, serverId, clusterId })]);
  }
}
