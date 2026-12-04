interface Bucket { startedAt: number; count: number }

export class FixedWindowRateLimiter {
  private readonly buckets = new Map<string, Bucket>();

  public constructor(
    private readonly limit: number,
    private readonly windowMs: number,
    private readonly maximumBuckets = 100_000,
  ) {
    if (!Number.isInteger(limit) || limit < 1 || !Number.isFinite(windowMs) || windowMs < 1
      || !Number.isInteger(maximumBuckets) || maximumBuckets < 1)
      throw new Error("Invalid rate limiter configuration");
  }

  public consume(key: string, now = Date.now()): { allowed: boolean; retryAfterSeconds: number } {
    const existing = this.buckets.get(key);
    if (existing === undefined) {
      if (this.buckets.size >= this.maximumBuckets) this.prune(now);
      if (this.buckets.size >= this.maximumBuckets)
        return { allowed: false, retryAfterSeconds: Math.max(1, Math.ceil(this.windowMs / 1000)) };
      this.buckets.set(key, { startedAt: now, count: 1 });
      return { allowed: true, retryAfterSeconds: 0 };
    }
    if (now - existing.startedAt >= this.windowMs) {
      this.buckets.set(key, { startedAt: now, count: 1 });
      return { allowed: true, retryAfterSeconds: 0 };
    }
    if (existing.count >= this.limit) {
      return { allowed: false, retryAfterSeconds: Math.max(1, Math.ceil((existing.startedAt + this.windowMs - now) / 1000)) };
    }
    existing.count++;
    return { allowed: true, retryAfterSeconds: 0 };
  }

  private prune(now: number): void {
    for (const [key, bucket] of this.buckets)
      if (now - bucket.startedAt >= this.windowMs) this.buckets.delete(key);
  }
}
