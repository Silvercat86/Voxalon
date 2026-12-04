const assert = require("node:assert/strict");
const { BinaryOpcode, createDropChangeBatchPacket } = require("../dist/protocol.js");

const packet = createDropChangeBatchPacket(17, [
  { kind: "remove", id: 42 },
  { kind: "spawn", drop: { id: 43, itemId: 2, count: 7, x: 1.5, y: 2.5, z: 3.5,
    vx: .25, vy: .5, vz: -.25, resting: false } },
]);
assert.equal(packet[2], BinaryOpcode.DropChangeBatch);
assert.equal(packet.readUInt16LE(8), 2);
assert.equal(packet.length, 10 + 5 + 34);
assert.equal(packet[10], 0);
assert.equal(packet.readUInt32LE(11), 42);
assert.equal(packet[15], 1);
assert.equal(packet.readUInt32LE(16), 43);
assert.equal(packet.readUInt16LE(20), 2);
assert.equal(packet.readUInt16LE(22), 7);
assert.equal(packet.readFloatLE(24), 1.5);
assert.equal(packet.readFloatLE(28), 2.5);
assert.equal(packet.readFloatLE(32), 3.5);
assert.equal(packet.readFloatLE(36), .25);
assert.equal(packet.readFloatLE(40), .5);
assert.equal(packet.readFloatLE(44), -.25);
assert.equal(packet[48], 0);
assert.throws(() => createDropChangeBatchPacket(18, Array.from({ length: 65 }, () => ({ kind: "remove", id: 1 }))), RangeError);
console.log("Batched drop change packet layout: OK");
