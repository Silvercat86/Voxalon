const assert = require("node:assert/strict");
const { FixedWindowRateLimiter } = require("../dist/fixed-window-rate-limiter");

const limiter = new FixedWindowRateLimiter(2, 1000);
assert.equal(limiter.consume("client", 1000).allowed, true);
assert.equal(limiter.consume("client", 1100).allowed, true);
const blocked = limiter.consume("client", 1200);
assert.equal(blocked.allowed, false);
assert.equal(blocked.retryAfterSeconds, 1);
assert.equal(limiter.consume("other", 1200).allowed, true);
assert.equal(limiter.consume("client", 2000).allowed, true);

const bounded = new FixedWindowRateLimiter(1, 1000, 2);
assert.equal(bounded.consume("first", 1000).allowed, true);
assert.equal(bounded.consume("second", 1000).allowed, true);
assert.equal(bounded.consume("third", 1000).allowed, false);
assert.equal(bounded.consume("third", 2000).allowed, true);
console.log("Identity fixed-window rate limits: OK");
