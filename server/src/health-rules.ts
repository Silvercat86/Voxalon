import { PlayerLifeState } from "./player-state-store";

export interface RegeneratingHealthState {
  health: number;
  lifeState: PlayerLifeState;
  lastDamagedAt: number;
  lastRegeneratedAt: number;
  saturation: number;
}

export function applyRegenerationIfEligible(state: RegeneratingHealthState, now: number,
  saturatedDelayMs = 2_000, emptyDelayMs = 4_000, amount = 1, maximumHealth = 20): boolean {
  const delayMs = state.saturation > 0 ? saturatedDelayMs : emptyDelayMs;
  if (state.lifeState !== "alive" || state.health <= 0 || state.health >= maximumHealth ||
      now - state.lastDamagedAt < delayMs || now - state.lastRegeneratedAt < delayMs) return false;
  state.health = Math.min(maximumHealth, state.health + Math.max(1, Math.floor(amount)));
  if (state.saturation > 0) state.saturation = Math.max(0, state.saturation - 1);
  state.lastRegeneratedAt = now;
  return true;
}
