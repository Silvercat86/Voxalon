const assert = require("node:assert/strict");
const { readdirSync } = require("node:fs");
const { join } = require("node:path");
const { checkDatabaseReadiness, CONTROL_PLANE_SCHEMA_VERSION } = require("../dist/control-plane/readiness");

const migrationNumbers = readdirSync(join(__dirname, "..", "migrations", "control-plane"))
  .map(name => Number(/^([0-9]{6})_.*\.js$/.exec(name)?.[1] ?? 0));
assert.equal(CONTROL_PLANE_SCHEMA_VERSION, Math.max(...migrationNumbers),
  "control-plane readiness must expect the latest migration");

(async () => {
  let observedValues;
  const ready = await checkDatabaseReadiness({
    async query(_text, values) {
      observedValues = values;
      return { rows: [{ version: String(CONTROL_PLANE_SCHEMA_VERSION) }] };
    },
  });
  assert.deepEqual(observedValues, ["control-plane"]);
  assert.deepEqual(ready, {
    ready: true,
    reason: "ready",
    expectedMigrationVersion: CONTROL_PLANE_SCHEMA_VERSION,
    migrationVersion: CONTROL_PLANE_SCHEMA_VERSION,
  });

  const missing = await checkDatabaseReadiness({ async query() { return { rows: [] }; } });
  assert.equal(missing.ready, false);
  assert.equal(missing.reason, "schema_missing");

  const outdated = await checkDatabaseReadiness({ async query() { return { rows: [{ version: 0 }] }; } });
  assert.equal(outdated.ready, false);
  assert.equal(outdated.reason, "schema_outdated");
  assert.equal(outdated.migrationVersion, 0);

  const missingTable = await checkDatabaseReadiness({
    async query() { throw Object.assign(new Error("missing"), { code: "42P01" }); },
  });
  assert.equal(missingTable.reason, "schema_missing");

  const unavailable = await checkDatabaseReadiness({
    async query() { throw Object.assign(new Error("offline"), { code: "ECONNREFUSED" }); },
  });
  assert.equal(unavailable.ready, false);
  assert.equal(unavailable.reason, "database_unavailable");

  console.log("Control-plane database readiness rules passed");
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
