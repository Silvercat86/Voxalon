const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");

const source = readFileSync(require("node:path").join(__dirname, "..", "tools", "analytics-report.js"), "utf8");
assert.match(source, /cohort_day >= \(current_date - \$1::integer\)/, "D1/D7 cohort cutoff must subtract an explicitly typed day count from a date");
assert.match(source, /CONTROL_PLANE_DATABASE_URL/, "reports must use the lower-privilege application database identity");
console.log("Analytics report query contract: OK");
