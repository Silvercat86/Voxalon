export type OnlineAdPlacement = "interstitial" | "rewarded";

interface PendingAd {
  id: string;
  placement: OnlineAdPlacement;
  offeredAt: number;
  startedAt?: number;
  campaignId?: string;
}

/** Server-owned, bounded ad state. A client cannot create a protected interval on its own. */
export class OnlineAdSession {
  private pending?: PendingAd;
  private nextInterstitialAt: number;

  constructor(now: number, private readonly interstitialIntervalMs = 60_000) {
    this.nextInterstitialAt = now + interstitialIntervalMs;
  }

  public canOffer(placement: OnlineAdPlacement, now: number): boolean {
    this.expire(now);
    return this.pending === undefined && (placement !== "interstitial" || now >= this.nextInterstitialAt);
  }

  public offer(placement: OnlineAdPlacement, id: string, now: number, campaignId?: string): boolean {
    if (!id || !this.canOffer(placement, now)) return false;
    this.pending = { id, placement, offeredAt: now, ...(campaignId === undefined ? {} : { campaignId }) };
    return true;
  }

  public start(id: string, now: number): boolean {
    this.expire(now);
    if (this.pending?.id !== id || this.pending.startedAt !== undefined) return false;
    this.pending.startedAt = now;
    if (this.pending.placement === "interstitial")
      this.nextInterstitialAt = now + this.interstitialIntervalMs;
    return true;
  }

  public finish(id: string, now: number, requireStarted = false): PendingAd | undefined {
    this.expire(now);
    if (this.pending?.id !== id || (requireStarted && this.pending.startedAt === undefined)) return undefined;
    const finished = this.pending;
    if (finished.placement === "interstitial" && finished.startedAt !== undefined)
      this.nextInterstitialAt = now + this.interstitialIntervalMs;
    this.pending = undefined;
    return finished;
  }

  public isProtected(now: number): boolean {
    this.expire(now);
    return this.pending?.startedAt !== undefined;
  }

  private expire(now: number): void {
    if (this.pending === undefined) return;
    // A started rewarded ad has no viewing deadline; the offer stays bound to this session.
    if (this.pending.placement === "rewarded" && this.pending.startedAt !== undefined) return;
    const since = now - (this.pending.startedAt ?? this.pending.offeredAt);
    if (since >= (this.pending.startedAt === undefined ? 15_000 : 120_000)) {
      if (this.pending.placement === "interstitial" && this.pending.startedAt !== undefined)
        this.nextInterstitialAt = now + this.interstitialIntervalMs;
      this.pending = undefined;
    }
  }
}
