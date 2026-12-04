const assert = require("node:assert/strict");
const { stepDropMotion } = require("../dist/drop-motion");

const floor = (x, y, z) => y === 0;
let drop = { x: 2.5, y: 4.5, z: 2.5, vx: .12, vy: .12, vz: 0, resting: false };
for (let i = 0; i < 200 && !drop.resting; i++) drop = stepDropMotion(drop, floor);
assert(drop.resting, "drop must eventually sleep on the voxel floor");
assert(drop.y >= 1.125 && drop.y < 1.36, "floor collision must include item half width");
assert(drop.x > 2.5, "horizontal launch velocity must move the drop");
assert.deepEqual(stepDropMotion(drop, floor), drop, "sleeping drops must cost no movement");

const wall = (x, y, z) => y === 0 || (x === 3 && y < 4);
let againstWall = { x: 2.5, y: 2, z: 2.5, vx: .18, vy: 0, vz: 0, resting: false };
for (let i = 0; i < 10; i++) againstWall = stepDropMotion(againstWall, wall);
assert(againstWall.x < 3 && againstWall.vx === 0, "solid partial blocks must stop horizontal motion");

const flower = (x, y, z) => y === 0; // Plant voxels are omitted by the collision adapter.
const throughFlower = stepDropMotion({ x: 2.5, y: 2, z: 2.5, vx: 0, vy: 0, vz: 0, resting: false }, flower);
assert(throughFlower.y < 2, "non-colliding plants must allow falling");
let falling = { x: 2.5, y: 50, z: 2.5, vx: 0, vy: 0, vz: 0, resting: false };
falling = stepDropMotion(falling, () => false);
assert(Math.abs(falling.vy + .0392) < .0003, "item gravity and air drag must match Minecraft tick order");
for (let i = 0; i < 15; i++) falling = stepDropMotion(falling, () => false);
assert(falling.vy < -.4, "falling speed must not be capped at the old slow limit");
const checkedVoxels = [];
stepDropMotion({ x: 2.5, y: 4.5, z: 2.5, vx: 0, vy: 0, vz: 0, resting: false },
  (x, y, z) => { checkedVoxels.push([x, y, z]); return false; });
assert.deepEqual(checkedVoxels, [[2, 4, 2]], "collision must query a shared corner voxel only once");
console.log("Drop voxel motion, sleeping, wall and plant rules: OK");
