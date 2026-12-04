import { worldPolicy } from "./anarchy-policy";

/** Actual player arrival point. Zone geometry remains centred on worldPolicy.spawnX/Z. */
export const playerSpawn = {
  x: Number(process.env.SPAWN_X ?? worldPolicy.spawnX),
  y: worldPolicy.spawnY,
  z: Number(process.env.SPAWN_Z ?? worldPolicy.spawnZ),
};

/** Allows tests or explicit server configuration code to replace the arrival point. */
export function setPlayerSpawn(position: { x: number; y: number; z: number }): void {
  playerSpawn.x = position.x;
  playerSpawn.y = position.y;
  playerSpawn.z = position.z;
}
