const assert = require("node:assert/strict");
const { WorldEventSystem } = require("../dist/application/world-event-system.js");

async function main() {
  const calls = [];
  const errors = [];
  const events = new WorldEventSystem((id, error) => errors.push({ id, message: error.message }));
  events.register({ id: "meteor", recover: async () => calls.push("recover:meteor"),
    tick: async now => { calls.push(`tick:meteor:${now}`); throw new Error("failed"); } });
  events.register({ id: "other", recover: async () => calls.push("recover:other"),
    tick: async now => calls.push(`tick:other:${now}`) });
  assert.throws(() => events.register({ id: "other", recover: async () => {}, tick: async () => {} }));
  await events.recover();
  await events.tick(123);
  assert.deepEqual(calls, ["recover:meteor", "recover:other", "tick:meteor:123", "tick:other:123"]);
  assert.deepEqual(errors, [{ id: "meteor", message: "failed" }]);
  console.log("World event recovery, concurrent ticks and failure isolation: OK");
}

main().catch(error => { console.error(error); process.exitCode = 1; });
