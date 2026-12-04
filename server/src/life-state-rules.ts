import { PlayerLifeState } from "./player-state-store";

export function canPerformLivingAction(lifeState: PlayerLifeState): boolean {
  return lifeState === "alive";
}
