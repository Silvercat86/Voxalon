/** Minecraft-style hand ejection, in blocks per 20 Hz simulation step. */
export function dropThrowFromPose(pose: { x: number; y: number; z: number; yaw: number; pitch: number },
    random: () => number = Math.random): {
    x: number; y: number; z: number; vx: number; vy: number; vz: number } {
  const yaw = pose.yaw * Math.PI / 180;
  const pitch = pose.pitch * Math.PI / 180;
  const horizontal = Math.cos(pitch);
  const forwardX = Math.sin(yaw) * horizontal;
  const forwardY = -Math.sin(pitch);
  const forwardZ = Math.cos(yaw) * horizontal;
  const spread = random() * Math.PI * 2;
  const spreadSpeed = random() * .02;
  return {
    x: pose.x,
    y: pose.y + 1.5, // Eye height 1.8, then 0.3 below the eyes.
    z: pose.z,
    vx: forwardX * .3 + Math.cos(spread) * spreadSpeed,
    vy: .1 + forwardY * .3 + (random() - random()) * .1,
    vz: forwardZ * .3 + Math.sin(spread) * spreadSpeed,
  };
}
