const assert = require("node:assert/strict");
const { ConnectionActionBudget } = require("../dist/connection-action-budget");

const budget = new ConnectionActionBudget();
for (let index = 0; index < 240; index++) assert.equal(budget.tryConsume("gameplay", 1000), true);
assert.equal(budget.tryConsume("gameplay", 1000), false, "Burst must be bounded");
assert.equal(budget.tryConsume("gameplay", 1100), true, "Normal refill must remain usable");
const fastMiningBudget = new ConnectionActionBudget();
for (let tick = 0; tick < 100; tick++) {
  assert.equal(fastMiningBudget.tryConsume("gameplay", 1000 + tick * 50), true);
  assert.equal(fastMiningBudget.tryConsume("gameplay", 1000 + tick * 50), true,
    "A one-tick Start + Complete pair must fit the gameplay packet budget");
}
for (let index = 0; index < 240; index++) fastMiningBudget.tryConsume("gameplay", 7000);
assert.equal(fastMiningBudget.tryConsume("gameplay", 7000), false,
  "An instantaneous gameplay packet flood must still be bounded");
for (let index = 0; index < 160; index++) budget.tryConsume("movement", 2000);
assert.equal(budget.tryConsume("movement", 2000), false, "Sustained movement spam must be bounded");
assert.equal(budget.tryConsume("chunks", 2000), true, "Independent chunk budget must not starve normal traffic");
console.log("General connection action budget: OK");
