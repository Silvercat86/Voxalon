const assert = require("node:assert/strict");
const { AUTHORITATIVE_POSITION_PAYLOAD_SIZE, BINARY_HEADER_SIZE, BinaryOpcode, createAuthoritativePositionPacket, createEntityHealthPacket } = require("../dist/protocol");

const packet = createAuthoritativePositionPacket(17, 42, 801.5, 100, 799.25);
assert.equal(packet.length, BINARY_HEADER_SIZE + AUTHORITATIVE_POSITION_PAYLOAD_SIZE);
assert.equal(packet[2], BinaryOpcode.AuthoritativePosition);
assert.equal(packet.readUInt32LE(BINARY_HEADER_SIZE), 42);
assert.equal(packet.readFloatLE(BINARY_HEADER_SIZE + 4), 801.5);
assert.equal(packet.readFloatLE(BINARY_HEADER_SIZE + 8), 100);
assert.equal(packet.readFloatLE(BINARY_HEADER_SIZE + 12), 799.25);
const health = createEntityHealthPacket(18, 42, 19);
assert.equal(health[2], BinaryOpcode.EntityHealth);
assert.equal(health.readUInt32LE(BINARY_HEADER_SIZE), 42);
assert.equal(health.readUInt16LE(BINARY_HEADER_SIZE + 4), 19);
console.log("Authoritative position packet: OK");
