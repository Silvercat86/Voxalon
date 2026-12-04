const assert = require("node:assert/strict");
const { BlockContainerHandles } = require("../dist/block-container-handles");

const handles = new BlockContainerHandles(() => 42);
const a = { x: 1, y: 64, z: 1 }, b = { x: 2, y: 64, z: 2 };
assert.equal(handles.handle(a), 42);
assert.equal(handles.handle(a), 42, "A position retains its transport handle across close/reopen");
assert.equal(handles.handle(b), 43, "A hash collision receives a separate transport handle");
assert.notEqual(handles.positionKey(42), handles.positionKey(43), "Server identity remains position-specific");
assert.equal(handles.handle(a), 42, "Destroyed/reopened positions retain their reserved handle during this process");
assert.notEqual(handles.handle({ x: 3, y: 64, z: 3 }), 42, "A new position cannot alias a tombstoned handle");
const constrained = new BlockContainerHandles(() => 1, 2);
constrained.handle({ x: 1, y: 1, z: 1 });
constrained.handle({ x: 2, y: 1, z: 1 });
assert.throws(() => constrained.handle({ x: 3, y: 1, z: 1 }), /exhausted/, "Allocator fails closed on exhaustion");
assert.equal(constrained.allocationFailureCount, 1);
console.log("Collision-safe block container handles: OK");
