const assert = require("node:assert/strict");
const { withinDropPickupBox } = require("../dist/drop-pickup");
const { BinaryOpcode, createDropPickedUpPacket } = require("../dist/protocol");

const player = { x: 0, y: 10, z: 0 };
assert(withinDropPickupBox(player, { x: 1.42, y: 10, z: 1.42 }));
assert(!withinDropPickupBox(player, { x: 1.43, y: 10, z: 0 }));
assert(withinDropPickupBox(player, { x: 0, y: 9.38, z: 0 }));
assert(!withinDropPickupBox(player, { x: 0, y: 9.37, z: 0 }));
assert(withinDropPickupBox(player, { x: 0, y: 12.42, z: 0 }));
assert(!withinDropPickupBox(player, { x: 0, y: 12.43, z: 0 }));
const pickupCue = createDropPickedUpPacket(17, 42, { x: 1.5, y: 10.25, z: -3.5 });
assert.equal(pickupCue.length, 24);
assert.equal(pickupCue.readUInt8(2), BinaryOpcode.DropPickedUp);
assert.equal(pickupCue.readUInt32LE(8), 42);
assert.equal(pickupCue.readFloatLE(12), 1.5);
assert.equal(pickupCue.readFloatLE(16), 10.25);
assert.equal(pickupCue.readFloatLE(20), -3.5);
console.log("Vanilla player/item pickup intersection: OK");
