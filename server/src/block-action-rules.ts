export interface BlockCell { x: number; y: number; z: number }
export interface PlayerBody { x: number; y: number; z: number }

export function isBlockActionRateLimited(lastActionAt: number, now: number, minimumIntervalMs: number): boolean {
  return minimumIntervalMs > 0 && now - lastActionAt < minimumIntervalMs;
}

export function minimumAcceptedBreakDurationMs(expectedDurationMs: number, earlyTolerance = 0.2): number {
  const tolerance = Math.min(1, Math.max(0, earlyTolerance));
  return Math.max(0, Math.floor(expectedDurationMs * (1 - tolerance)));
}

export function isNewerSequence(candidate: number, previous: number): boolean {
  const distance = (candidate - previous) >>> 0;
  return distance !== 0 && distance < 0x80000000;
}

export function blockIntersectsAnyPlayer(position: BlockCell, players: Iterable<PlayerBody>): boolean {
  for (const player of players) {
    const overlapsX = player.x + 0.3 > position.x && player.x - 0.3 < position.x + 1;
    const overlapsZ = player.z + 0.3 > position.z && player.z - 0.3 < position.z + 1;
    const overlapsY = player.y + 1.8 > position.y && player.y < position.y + 1;
    if (overlapsX && overlapsY && overlapsZ) return true;
  }
  return false;
}
