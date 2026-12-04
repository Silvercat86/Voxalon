import { randomUUID } from "node:crypto";
import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import { dirname } from "node:path";
import { LocalAnalyticsArchive } from "./local-analytics-archive";

export type CentralAnalyticsKind = string;
export interface CentralAnalyticsRecord {
  eventId: string;
  type: CentralAnalyticsKind;
  playerId: string;
  connectionId: string;
  occurredAt: string;
  payload?: Record<string, string | number | boolean>;
}
export interface CentralAnalyticsEmitterOptions {
  baseUrl?: string; serviceToken?: string; outboxPath: string; maxEvents: number; flushIntervalMs: number; requestTimeoutMs: number;
  localArchivePath?: string;
  persistIntervalMs?: number; maxBatchesPerFlush?: number; flushBudgetMs?: number;
  onError?: (event: string, fields: Record<string, unknown>) => void;
}

export interface CentralAnalyticsMetrics {
  analytics_queue_depth: number;
  analytics_dropped_events: number;
  analytics_flush_failures: number;
  analytics_oldest_event_age: number;
  successful_flush_events: number;
  local_analytics_queue_depth: number;
  local_analytics_dropped_events: number;
  local_analytics_write_failures: number;
}

/** Durable, bounded analytics queue. Gameplay handlers never await it. */
export class CentralAnalyticsEmitter {
  private readonly enabled: boolean;
  private readonly localArchive?: LocalAnalyticsArchive;
  private readonly records: CentralAnalyticsRecord[] = [];
  private readonly pendingBeforeLoad: CentralAnalyticsRecord[] = [];
  private readonly ready: Promise<void>;
  private loaded = false;
  private dirtyVersion = 0;
  private persistedVersion = 0;
  private persistChain: Promise<void> = Promise.resolve();
  private persistTimer?: NodeJS.Timeout;
  private flushInFlight?: Promise<void>;
  private droppedEvents = 0;
  private flushFailures = 0;
  private successfulFlushEvents = 0;
  private readonly timer?: NodeJS.Timeout;

  constructor(private readonly options: CentralAnalyticsEmitterOptions) {
    this.enabled = Boolean(options.baseUrl && options.serviceToken);
    if (options.localArchivePath)
      this.localArchive = new LocalAnalyticsArchive(options.localArchivePath, options.maxEvents, options.onError);
    this.ready = this.enabled ? this.load().finally(() => {
      this.loaded = true;
      for (const record of this.pendingBeforeLoad) this.enqueue(record);
      this.pendingBeforeLoad.length = 0;
    }) : Promise.resolve();
    if (this.enabled) {
      this.timer = setInterval(() => void this.flush(), options.flushIntervalMs);
      this.timer.unref();
    }
  }

  record(type: CentralAnalyticsKind, playerId: string, connectionId: string, payload?: Record<string, string | number | boolean>): void {
    if (!this.enabled && !this.localArchive) return;
    if (!/^[a-z][a-z0-9_]{0,63}$/.test(type)) {
      this.options.onError?.("analytics_invalid_event_type", { type });
      return;
    }
    if (payload && (Object.keys(payload).length > 12 || Object.entries(payload).some(([key, value]) =>
      !/^[a-z][a-z0-9_]{0,31}$/.test(key) ||
      typeof value === "string" && value.length > 96 ||
      typeof value === "number" && !Number.isFinite(value)))) {
      this.options.onError?.("analytics_invalid_event_payload", { type });
      return;
    }
    const record: CentralAnalyticsRecord = { eventId: randomUUID(), type, playerId, connectionId, occurredAt: new Date().toISOString(), ...(payload ? { payload } : {}) };
    this.localArchive?.record(record);
    if (!this.enabled) return;
    if (!this.loaded) {
      if (this.pendingBeforeLoad.length >= this.options.maxEvents) {
        this.pendingBeforeLoad.shift();
        this.droppedEvents++;
      }
      this.pendingBeforeLoad.push(record);
    }
    else this.enqueue(record);
  }

  async flush(): Promise<void> {
    if (!this.enabled) return;
    if (this.flushInFlight) return this.flushInFlight;
    const running = this.drain();
    this.flushInFlight = running;
    try { await running; } finally { if (this.flushInFlight === running) this.flushInFlight = undefined; }
  }

  snapshotMetricsAndReset(): CentralAnalyticsMetrics {
    const oldest = this.loaded ? this.records[0] : this.pendingBeforeLoad[0];
    const local = this.localArchive?.snapshotMetricsAndReset() ??
      { queueDepth: 0, droppedEvents: 0, writeFailures: 0 };
    const metrics: CentralAnalyticsMetrics = {
      analytics_queue_depth: this.records.length + this.pendingBeforeLoad.length,
      analytics_dropped_events: this.droppedEvents,
      analytics_flush_failures: this.flushFailures,
      analytics_oldest_event_age: oldest === undefined ? 0 : Math.max(0, Math.floor((Date.now() - Date.parse(oldest.occurredAt)) / 1000)),
      successful_flush_events: this.successfulFlushEvents,
      local_analytics_queue_depth: local.queueDepth,
      local_analytics_dropped_events: local.droppedEvents,
      local_analytics_write_failures: local.writeFailures,
    };
    this.droppedEvents = this.flushFailures = this.successfulFlushEvents = 0;
    return metrics;
  }

  async close(): Promise<void> {
    if (this.timer) clearInterval(this.timer);
    if (this.persistTimer) clearTimeout(this.persistTimer);
    await this.localArchive?.close();
    await this.flush();
    await this.persistNow();
  }

  private enqueue(record: CentralAnalyticsRecord): void {
    if (this.records.length >= this.options.maxEvents) {
      this.records.shift();
      this.droppedEvents++;
      this.options.onError?.("central_analytics_outbox_overflow", { maxEvents: this.options.maxEvents });
    }
    this.records.push(record);
    this.dirtyVersion++;
    this.schedulePersist();
  }

  private schedulePersist(): void {
    if (this.persistTimer) return;
    this.persistTimer = setTimeout(() => {
      this.persistTimer = undefined;
      void this.persistNow().catch(error => this.options.onError?.("central_analytics_outbox_write_failed",
        { message: error instanceof Error ? error.message : "unknown" }));
    }, Math.max(1, this.options.persistIntervalMs ?? 250));
    this.persistTimer.unref();
  }

  private async persistNow(): Promise<void> {
    if (!this.enabled) return;
    await this.ready;
    if (this.persistTimer) { clearTimeout(this.persistTimer); this.persistTimer = undefined; }
    if (this.persistedVersion >= this.dirtyVersion) return;
    this.persistChain = this.persistChain.catch(() => undefined).then(async () => {
      if (this.persistedVersion >= this.dirtyVersion) return;
      const version = this.dirtyVersion;
      await this.persist(this.records.slice());
      this.persistedVersion = version;
    });
    await this.persistChain;
    if (this.persistedVersion < this.dirtyVersion) this.schedulePersist();
  }

  private async drain(): Promise<void> {
    try { await this.persistNow(); }
    catch (error) {
      this.options.onError?.("central_analytics_outbox_write_failed", { message: error instanceof Error ? error.message : "unknown" });
      return;
    }
    const deadline = Date.now() + Math.max(1, this.options.flushBudgetMs ?? 4_000);
    const maxBatches = Math.max(1, this.options.maxBatchesPerFlush ?? 10);
    for (let count = 0; count < maxBatches && this.records.length > 0 && Date.now() < deadline; count++) {
      try { await this.persistNow(); } catch (error) {
        this.options.onError?.("central_analytics_outbox_write_failed", { message: error instanceof Error ? error.message : "unknown" });
        break;
      }
      const batch = this.records.slice(0, 100);
    try {
      const response = await fetch(new URL("/internal/v1/analytics/events", this.options.baseUrl), {
        method: "POST", headers: { authorization: `Bearer ${this.options.serviceToken}`, "content-type": "application/json" },
        body: JSON.stringify({ events: batch }), signal: AbortSignal.timeout(this.options.requestTimeoutMs),
      });
      if (!response.ok) throw new Error(`status_${response.status}`);
      await response.json();
      const sentIds = new Set(batch.map(record => record.eventId));
      for (let index = this.records.length - 1; index >= 0; index--)
        if (sentIds.has(this.records[index].eventId)) this.records.splice(index, 1);
      this.successfulFlushEvents += batch.length;
      this.dirtyVersion++;
      await this.persistNow();
    } catch (error) {
      this.flushFailures++;
      this.options.onError?.("central_analytics_flush_failed", { message: error instanceof Error ? error.message : "unknown", queued: this.records.length });
      break;
    }
    }
  }

  private async load(): Promise<void> {
    try {
      const parsed: unknown = JSON.parse(await readFile(this.options.outboxPath, "utf8"));
      if (!Array.isArray(parsed)) throw new Error("not_array");
      for (const record of parsed.slice(-this.options.maxEvents)) if (isRecord(record)) this.records.push(record);
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== "ENOENT") this.options.onError?.("central_analytics_outbox_load_failed", { message: error instanceof Error ? error.message : "unknown" });
    }
  }

  private async persist(snapshot: readonly CentralAnalyticsRecord[]): Promise<void> {
    await mkdir(dirname(this.options.outboxPath), { recursive: true });
    const partial = `${this.options.outboxPath}.partial`;
    await writeFile(partial, JSON.stringify(snapshot), { mode: 0o600 });
    await rename(partial, this.options.outboxPath);
  }
}
function isRecord(value: unknown): value is CentralAnalyticsRecord {
  if (typeof value !== "object" || value === null || Array.isArray(value)) return false;
  const record = value as Record<string, unknown>;
  return typeof record.eventId === "string" && typeof record.type === "string" && typeof record.playerId === "string" && typeof record.connectionId === "string" && typeof record.occurredAt === "string";
}
