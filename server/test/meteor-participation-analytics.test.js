const assert = require("node:assert/strict");
const { MeteorParticipationAnalytics } = require("../dist/meteor-participation-analytics");

const tracker = new MeteorParticipationAnalytics();
assert.equal(tracker.arrive("one", 10, 50), undefined);
assert.deepEqual(tracker.expose("one", 4), { meteor_event_id: "one", server_ccu: 4 });
assert.equal(tracker.expose("one", 5), undefined);
assert.equal(tracker.arrive("one", 65, 100), undefined);
assert.deepEqual(tracker.arrive("one", 64, 150), {
  meteor_event_id: "one", distance: 64, time_since_session_ready_ms: 150,
});
assert.equal(tracker.arrive("one", 1, 200), undefined);
assert.deepEqual(tracker.open("one"), { meteor_event_id: "one" });
assert.equal(tracker.open("one"), undefined);
assert.deepEqual(tracker.expose("two", 2), { meteor_event_id: "two", server_ccu: 2 });
assert.deepEqual(tracker.open("two"), { meteor_event_id: "two" });
console.log("Meteor participation analytics tests passed");
