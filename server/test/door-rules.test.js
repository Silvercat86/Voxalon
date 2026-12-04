const assert = require("node:assert/strict");
const { OAK_DOOR_BLOCK_ID, doorState, pairedDoorPosition, pairedDoorState, toggledDoorState, validDoorPair } = require("../dist/door-rules");

const lower = OAK_DOOR_BLOCK_ID | (2 << 8);
const upper = OAK_DOOR_BLOCK_ID | (6 << 8);
assert.equal(doorState(lower), 2);
assert.equal(pairedDoorState(2), 6);
assert.equal(validDoorPair(lower, upper), true);
assert.equal(validDoorPair(lower, OAK_DOOR_BLOCK_ID | (5 << 8)), false);
assert.deepEqual(pairedDoorPosition({ x: 1, y: 20, z: 2 }, 2), { x: 1, y: 21, z: 2 });
assert.deepEqual(pairedDoorPosition({ x: 1, y: 21, z: 2 }, 6), { x: 1, y: 20, z: 2 });
assert.equal(toggledDoorState(2), 10);
assert.equal(toggledDoorState(6), 14);
assert.equal(toggledDoorState(10), 2);
console.log("Two-part door state and orientation rules: OK");
