const assert = require("node:assert/strict");
const { ServerOperationalLogger } = require("../dist/server-logging.js");

const lines = [];
const logger = new ServerOperationalLogger(line => lines.push(JSON.parse(line)));
logger.info("join", { playerId: "guest-42", guestToken: "must-not-appear", nested: { apiSecret: "hidden" } });
logger.error("persistence_failed", new Error("disk unavailable"), { credential: "private", playerId: "guest-42" });

assert.equal(lines.length, 2);
assert.equal(lines[0].level, "info");
assert.equal(lines[0].event, "join");
assert.equal(lines[0].playerId, "guest-42");
assert.equal(lines[0].guestToken, "[redacted]");
assert.equal(lines[0].nested.apiSecret, "[redacted]");
assert.equal(lines[1].level, "error");
assert.equal(lines[1].event, "persistence_failed");
assert.equal(lines[1].credential, "[redacted]");
assert.deepEqual(lines[1].error, { name: "Error", message: "disk unavailable" });
console.log("Structured operational logging and secret redaction: OK");
