import { PlayerLifeState } from "./player-state-store";

export interface RespawnPlayerState {
  health: number;
  lifeState: PlayerLifeState;
  respawnAt?: number;
}

export function applyRespawnIfEligible(state: RespawnPlayerState, now: number): boolean {
  if (state.lifeState !== "dead" || state.respawnAt === undefined || now < state.respawnAt) return false;
  state.lifeState = "alive";
  state.respawnAt = undefined;
  state.health = 20;
  return true;
}
