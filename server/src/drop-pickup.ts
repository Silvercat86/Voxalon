/** Vanilla player pickup search: player AABB expanded 1 block in X/Z and 0.5 in Y. */
export function withinDropPickupBox(player: { x: number; y: number; z: number },
    drop: { x: number; y: number; z: number }): boolean {
  const horizontal = .3 + 1 + .125; // Player half-width, search expansion, item half-width.
  return Math.abs(drop.x - player.x) <= horizontal &&
    Math.abs(drop.z - player.z) <= horizontal &&
    drop.y >= player.y - .5 - .125 &&
    drop.y <= player.y + 1.8 + .5 + .125;
}
