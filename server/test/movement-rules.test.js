const assert = require("node:assert/strict");
const { MovementTimeBudget, isTransformSane } = require("../dist/movement-rules");

const origin = { x: 0, y: 70, z: 0 };
const at = 1_000;

// Ten legitimate 20 Hz movement frames arrive together after a 500 ms delay.
const delayed = new MovementTimeBudget(at);
let previous = origin;
for (let frame = 1; frame <= 10; frame++) {
  const next = { x: frame * 0.5, y: 70, z: 0 };
  assert.equal(delayed.tryAccept(previous, next, at + 500), true, `delayed frame ${frame}`);
  previous = next;
}
assert.equal(delayed.tryAccept(previous, { x: 10, y: 70, z: 0 }, at + 500), false,
  "A burst cannot create more movement time than actually elapsed");

const teleport = new MovementTimeBudget(at);
assert.equal(teleport.tryAccept(origin, { x: 30, y: 70, z: 0 }, at + 100), false,
  "Large horizontal teleport is still rejected");
assert.equal(teleport.tryAccept(origin, { x: 1, y: 70, z: 0 }, at + 100), true,
  "A rejected transform does not poison later valid movement");
assert.equal(teleport.tryAccept({ x: 1, y: 70, z: 0 }, { x: 100, y: 70, z: 0 }, at + 20_000), false,
  "Idle time cannot accumulate an unbounded teleport budget");

const vertical = new MovementTimeBudget(at);
assert.equal(vertical.tryAccept(origin, { x: 0, y: 42, z: 0 }, at + 1_000), true,
  "Legitimate fast free fall is accepted");
assert.equal(vertical.tryAccept({ x: 0, y: 42, z: 0 }, { x: 0, y: 98, z: 0 }, at + 1_000), false,
  "A fast upward teleport is rejected");
assert.equal(isTransformSane({ x: Number.NaN, y: 70, z: 0 }), false);
assert.equal(isTransformSane({ x: 0, y: Infinity, z: 0 }), false);

console.log("Server-time movement budget accepts delayed bursts and rejects teleports: OK");
