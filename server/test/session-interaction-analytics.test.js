const assert = require("node:assert/strict");
const { SessionInteractionAnalytics } = require("../dist/session-interaction-analytics");

const tracker = new SessionInteractionAnalytics();
assert.equal(tracker.firstEncounter("other", 12, 2, 1000), undefined, "contact before server join is ignored");
tracker.markReady(1000);
assert.deepEqual(tracker.firstEncounter("other", 12.4, 2, 1350), {
  other_player_id: "other", distance: 12, server_ccu: 2, time_since_session_ready_ms: 350,
});
assert.equal(tracker.firstEncounter("third", 7, 3, 1400), undefined, "encounter is first-only per connection");
assert.equal(tracker.firstPvpDamage("other", 0, 2, 1500), undefined, "zero damage is not PvP engagement");
assert.deepEqual(tracker.firstPvpDamage("other", 3, 2, 1600), {
  other_player_id: "other", damage: 3, server_ccu: 2, time_since_session_ready_ms: 600,
});
assert.equal(tracker.firstPvpDamage("other", 2, 2, 1700), undefined, "PvP engagement is first-only per connection");
console.log("First server-observed player contact and PvP engagement: OK");
