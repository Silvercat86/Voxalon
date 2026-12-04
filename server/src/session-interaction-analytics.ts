/** Per-connection first-contact markers. Call only after authoritative visibility/damage checks. */
export class SessionInteractionAnalytics {
  private readyAt?: number;
  private encountered = false;
  private engaged = false;

  markReady(now: number): void { this.readyAt = now; }
  elapsedSinceReady(now: number): number { return this.readyAt === undefined ? 0 : Math.max(0, now - this.readyAt); }

  firstEncounter(otherPlayerId: string, distance: number, serverCcu: number, now: number):
      Record<string, string | number> | undefined {
    if (this.readyAt === undefined || this.encountered || !otherPlayerId || !Number.isFinite(distance)) return undefined;
    this.encountered = true;
    return { other_player_id: otherPlayerId, distance: Math.round(distance), server_ccu: serverCcu,
      time_since_session_ready_ms: Math.max(0, now - this.readyAt) };
  }

  firstPvpDamage(otherPlayerId: string, damage: number, serverCcu: number, now: number):
      Record<string, string | number> | undefined {
    if (this.readyAt === undefined || this.engaged || !otherPlayerId || !(damage > 0)) return undefined;
    this.engaged = true;
    return { other_player_id: otherPlayerId, damage, server_ccu: serverCcu,
      time_since_session_ready_ms: Math.max(0, now - this.readyAt) };
  }
}
