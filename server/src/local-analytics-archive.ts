import { appendFile, mkdir } from "node:fs/promises";
import { join } from "node:path";
import type { CentralAnalyticsRecord } from "./central-analytics-emitter";

/** Append-only local game telemetry, independent of the optional control plane. */
export class LocalAnalyticsArchive {
  private readonly pending: CentralAnalyticsRecord[] = [];
  private timer?: NodeJS.Timeout;
  private inFlight?: Promise<void>;
  private droppedEvents = 0;
  private writeFailures = 0;

  constructor(private readonly directory: string, private readonly maximumPending: number,
    private readonly onError?: (event: string, fields: Record<string, unknown>) => void) {}

  record(record: CentralAnalyticsRecord): void {
    if (this.pending.length >= this.maximumPending) {
      this.pending.shift();
      this.droppedEvents++;
      this.onError?.("local_analytics_archive_overflow", { maximumPending: this.maximumPending });
    }
    this.pending.push(record);
    if (!this.timer) {
      this.timer = setTimeout(() => { this.timer = undefined; void this.flush(); }, 250);
      this.timer.unref();
    }
  }

  async flush(): Promise<void> {
    if (this.inFlight) return this.inFlight;
    const work = this.drain();
    this.inFlight = work;
    try { await work; } finally { if (this.inFlight === work) this.inFlight = undefined; }
  }

  async close(): Promise<void> {
    if (this.timer) { clearTimeout(this.timer); this.timer = undefined; }
    await this.flush();
    if (this.pending.length > 0)
      this.onError?.("local_analytics_archive_shutdown_pending", { queued: this.pending.length });
  }

  snapshotMetricsAndReset(): { queueDepth: number; droppedEvents: number; writeFailures: number } {
    const result = { queueDepth: this.pending.length, droppedEvents: this.droppedEvents,
      writeFailures: this.writeFailures };
    this.droppedEvents = this.writeFailures = 0;
    return result;
  }

  private async drain(): Promise<void> {
    if (this.pending.length === 0) return;
    try {
      await mkdir(this.directory, { recursive: true, mode: 0o2750 });
      while (this.pending.length > 0) {
        const date = this.pending[0].occurredAt.slice(0, 10);
        const records: CentralAnalyticsRecord[] = [];
        for (const record of this.pending) {
          if (records.length >= 500 || !record.occurredAt.startsWith(date)) break;
          records.push(record);
        }
        await appendFile(join(this.directory, date + ".jsonl"),
          records.map(record => JSON.stringify(record)).join("\n") + "\n", { encoding: "utf8", mode: 0o640 });
        this.pending.splice(0, records.length);
      }
    } catch (error) {
      this.writeFailures++;
      this.onError?.("local_analytics_archive_write_failed", {
        message: error instanceof Error ? error.message : "unknown", queued: this.pending.length,
      });
      if (!this.timer) {
        this.timer = setTimeout(() => { this.timer = undefined; void this.flush(); }, 5_000);
        this.timer.unref();
      }
    }
  }
}
