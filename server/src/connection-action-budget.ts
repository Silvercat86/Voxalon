export type ActionBudgetClass = "movement" | "gameplay" | "inventory" | "chunks" | "control";

const limits: Record<ActionBudgetClass, { capacity: number; refillPerSecond: number }> = {
  // Generous normal-play headroom; these buckets are only a last line of defence
  // against sustained packet floods.
  movement: { capacity: 160, refillPerSecond: 120 },
  // Start + Complete can arrive in the same tick for Efficiency IV tools.
  // Keep burst headroom while bounding sustained packet floods.
  gameplay: { capacity: 240, refillPerSecond: 180 },
  inventory: { capacity: 120, refillPerSecond: 60 },
  chunks: { capacity: 360, refillPerSecond: 180 },
  control: { capacity: 60, refillPerSecond: 20 },
};

export class ConnectionActionBudget {
  private readonly buckets = new Map<ActionBudgetClass, { tokens: number; at: number }>();

  public tryConsume(kind: ActionBudgetClass, now: number): boolean {
    const limit = limits[kind];
    const current = this.buckets.get(kind) ?? { tokens: limit.capacity, at: now };
    const elapsed = Math.max(0, now - current.at) / 1000;
    current.tokens = Math.min(limit.capacity, current.tokens + elapsed * limit.refillPerSecond);
    current.at = now;
    if (current.tokens < 1) { this.buckets.set(kind, current); return false; }
    current.tokens--;
    this.buckets.set(kind, current);
    return true;
  }
}
