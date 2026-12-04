const assert = require("node:assert/strict");
const { FurnaceOperationQueue } = require("../dist/furnace-operation-queue");

async function run() {
  const queue = new FurnaceOperationQueue();
  const first = { resolve: undefined, promise: undefined };
  first.promise = new Promise(resolve => { first.resolve = resolve; });
  const order = [];
  const a = { x: 1, y: 64, z: 1 };
  const b = { x: 2, y: 64, z: 1 };
  const operationA = queue.run(a, async () => { order.push("a-start"); await first.promise; order.push("a-end"); });
  const operationB = queue.run(a, async () => { order.push("b"); });
  const operationOther = queue.run(b, async () => { order.push("other"); });
  await new Promise(resolve => setImmediate(resolve));
  assert.deepEqual(order, ["a-start", "other"], "Different furnaces must not wait behind an unrelated operation");
  // This models the old bug precisely: A has already performed its runtime
  // slot mutation and is paused in persistence. B must not touch that furnace
  // until A's durable finalizer releases the same queue boundary.
  let persistedSlots = 0;
  let runtimeSlots = 0;
  const delayedA = queue.run({ x: 9, y: 64, z: 9 }, async () => {
    runtimeSlots++;
    await first.promise;
    persistedSlots = runtimeSlots;
  });
  const delayedB = queue.run({ x: 9, y: 64, z: 9 }, async () => {
    runtimeSlots++;
    persistedSlots = runtimeSlots;
  });
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(runtimeSlots, 1, "Move B must not mutate runtime slots while A persistence is delayed");
  assert.equal(persistedSlots, 0, "A is deliberately paused before durable finalization");
  first.resolve();
  await Promise.all([operationA, operationB, operationOther, delayedA, delayedB]);
  assert.deepEqual(order, ["a-start", "other", "a-end", "b"], "One furnace must commit durable work in request order");
  assert.equal(runtimeSlots, 2);
  assert.equal(persistedSlots, 2, "Persisted pair must reflect A then B, never B then stale A");
  await queue.drain();
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(queue.activeFurnaceCount, 0, "Completed furnace keys must be released instead of accumulating forever");
  console.log("Per-furnace durable operation queue: OK");
}
run().catch(error => { console.error(error); process.exitCode = 1; });
