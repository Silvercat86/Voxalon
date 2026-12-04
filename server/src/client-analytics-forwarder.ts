import { createReadStream } from "node:fs";
import { readFile, readdir, rename, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { createInterface } from "node:readline";
import { parseArchivedClientEvents } from "./control-plane/client-analytics";

interface Cursor { file: string; line: number; }
const archiveFile = /^\d{4}-\d{2}-\d{2}\.jsonl$/;

/** Replays the durable JSONL archive to Control Plane with an atomically renamed cursor.
 * A crash after remote commit but before cursor commit only resends UUIDs; PostgreSQL deduplicates them. */
export class ClientAnalyticsForwarder {
  private timer?: NodeJS.Timeout;
  private inFlight?: Promise<void>;
  private cursor: Cursor | null = null;
  private loaded = false;
  private delivered = 0;
  private failures = 0;
  private lastSuccessAt: string | null = null;
  private lastFailureAt: string | null = null;

  constructor(private readonly directory: string, private readonly baseUrl: string,
    private readonly token: string, private readonly intervalMs = 30_000) {}

  start(): void {
    if (this.timer) return;
    this.timer = setInterval(() => void this.flush().catch(error => this.reportError(error)), this.intervalMs);
    this.timer.unref();
    void this.flush().catch(error => this.reportError(error));
  }

  status(): Record<string, unknown> {
    return { cursor: this.cursor, delivered: this.delivered, failures: this.failures,
      lastSuccessAt: this.lastSuccessAt, lastFailureAt: this.lastFailureAt };
  }

  async flush(): Promise<void> {
    if (this.inFlight) return this.inFlight;
    const work = this.replay();
    this.inFlight = work;
    try { await work; } finally { if (this.inFlight === work) this.inFlight = undefined; }
  }

  private async loadCursor(): Promise<void> {
    if (this.loaded) return;
    try {
      const raw = JSON.parse(await readFile(join(this.directory, ".client-analytics-forwarder.json"), "utf8")) as Cursor;
      if (typeof raw.file !== "string" || !archiveFile.test(raw.file) ||
          !Number.isSafeInteger(raw.line) || raw.line < 0) throw new Error("analytics_invalid_cursor");
      this.cursor = raw;
    } catch (error) {
      if (!(error instanceof Error && "code" in error && error.code === "ENOENT")) throw error;
    }
    this.loaded = true;
  }

  private async commit(cursor: Cursor): Promise<void> {
    const path = join(this.directory, ".client-analytics-forwarder.json");
    const temp = `${path}.partial.${process.pid}`;
    // The analytics volume is group-shared with the game container, which takes backups.
    await writeFile(temp, JSON.stringify(cursor) + "\n", { mode: 0o640 });
    await rename(temp, path);
    this.cursor = cursor;
  }

  private async deliver(events: unknown[], cursor: Cursor): Promise<void> {
    const response = await fetch(new URL("/internal/v1/analytics/client-events", this.baseUrl), {
      method: "POST", headers: { authorization: `Bearer ${this.token}`, "content-type": "application/json" },
      body: JSON.stringify({ events }), signal: AbortSignal.timeout(10_000),
    });
    if (response.status !== 202) throw new Error(`analytics_forward_http_${response.status}`);
    await this.commit(cursor);
    this.delivered += events.length;
    this.lastSuccessAt = new Date().toISOString();
  }

  private async replay(): Promise<void> {
    await this.loadCursor();
    let batchesSent = 0;
    let files: string[];
    try { files = (await readdir(this.directory)).filter(file => archiveFile.test(file)).sort(); }
    catch (error) {
      if (error instanceof Error && "code" in error && error.code === "ENOENT") return;
      throw error;
    }
    if (!files.length) return;
    let position = this.cursor ? files.findIndex(file => file >= this.cursor!.file) : 0;
    if (position < 0) return;
    for (; position < files.length; position++) {
      const file = files[position];
      let lineNumber = this.cursor?.file === file ? this.cursor.line : 0;
      let index = 0;
      let batch: unknown[] = [];
      const reader = createInterface({ input: createReadStream(join(this.directory, file)), crlfDelay: Infinity });
      for await (const line of reader) {
        index++;
        if (index <= lineNumber) continue;
        if (!line) continue;
        try { batch.push(parseArchivedClientEvents([JSON.parse(line)])[0]); }
        catch { throw new Error(`analytics_forward_invalid_record:${file}:${index}`); }
        if (batch.length === 100) {
          await this.deliver(batch, { file, line: index });
          if (++batchesSent >= 20) return;
          lineNumber = index;
          batch = [];
        }
      }
      if (batch.length) {
        await this.deliver(batch, { file, line: index });
        if (++batchesSent >= 20) return;
      }
      if (position + 1 < files.length) await this.commit({ file: files[position + 1], line: 0 });
    }
  }

  private reportError(error: unknown): void {
    this.failures++;
    this.lastFailureAt = new Date().toISOString();
    console.error(JSON.stringify({ level: "error", event: "client_analytics_forward_failed",
      message: error instanceof Error ? error.message : "unknown", cursor: this.cursor }));
  }
}
