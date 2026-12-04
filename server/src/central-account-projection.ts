import { CentralGameServerAccountSnapshot } from "./central-account-client";

export interface AccountProjectionReader {
  getGameServerAccountSnapshot(accountId: string): Promise<CentralGameServerAccountSnapshot>;
}
export interface CentralAccountProjectionOptions {
  cacheTtlMs: number;
  /** Hard bound prevents connection churn from growing the cache forever. */
  maxEntries?: number;
  onError?: (event: "central_account_snapshot_failed", fields: { accountId: string }) => void;
}

interface CachedProjection { expiresAt: number; value: CentralGameServerAccountSnapshot; }

/**
 * Bounded, fail-closed cache for account-wide commerce state. Game persistence
 * never depends on it: a miss only withholds account benefits until the next
 * successful refresh.
 */
export class CentralAccountProjection {
  private readonly entries = new Map<string, CachedProjection>();
  private readonly cacheTtlMs: number;
  private readonly maxEntries: number;

  constructor(private readonly reader: AccountProjectionReader | undefined, private readonly options: CentralAccountProjectionOptions) {
    this.cacheTtlMs = Math.max(1_000, Math.min(options.cacheTtlMs, 24 * 60 * 60 * 1_000));
    this.maxEntries = Math.max(1, Math.min(options.maxEntries ?? 10_000, 100_000));
  }

  async resolve(accountId: string, force = false): Promise<CentralGameServerAccountSnapshot | undefined> {
    if (!this.reader) return undefined;
    const now = Date.now();
    const cached = this.entries.get(accountId);
    if (!force && cached && cached.expiresAt > now) return cached.value;
    try {
      const value = await this.reader.getGameServerAccountSnapshot(accountId);
      if (!this.entries.has(accountId) && this.entries.size >= this.maxEntries)
        this.entries.delete(this.entries.keys().next().value!);
      this.entries.set(accountId, { value, expiresAt: now + this.cacheTtlMs });
      return value;
    } catch {
      // Do not serve an expired snapshot after a control-plane failure.
      this.entries.delete(accountId);
      this.options.onError?.("central_account_snapshot_failed", { accountId });
      return undefined;
    }
  }

  forget(accountId: string): void { this.entries.delete(accountId); }
}
