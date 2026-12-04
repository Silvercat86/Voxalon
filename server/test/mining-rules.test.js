const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { resolve } = require("node:path");
const { resolveMiningRule } = require("../dist/mining-rules");

const fixturePath = resolve(__dirname, "fixtures/mining-rules.json");
const fixtures = JSON.parse(readFileSync(fixturePath, "utf8"));

for (const fixture of fixtures.cases) {
  const actual = resolveMiningRule(fixture.block, fixture.item);
  assert.equal(actual.canHarvestLoot, fixture.expected.canHarvestLoot, `${fixture.name}: loot eligibility`);
  assert.equal(actual.isEffectiveTool, fixture.expected.isEffectiveTool, `${fixture.name}: effective tool`);
  if (fixture.expected.requiredBreakDuration < 0)
    assert.equal(actual.requiredBreakDuration, Infinity, `${fixture.name}: unbreakable duration`);
  else
    assert.ok(Math.abs(actual.requiredBreakDuration - fixture.expected.requiredBreakDuration) < 0.00001,
      `${fixture.name}: expected ${fixture.expected.requiredBreakDuration}, got ${actual.requiredBreakDuration}`);
}

console.log("Shared mining rule fixtures: OK");
