const assert = require("node:assert/strict");
const { EventUiRegistry } = require("../dist/application/event-ui-registry.js");

const updates = [];
const registry = new EventUiRegistry(state => updates.push(state));
const primitives = [
  { kind: "title", x: 24, y: 14, width: 175, height: 48, fontSize: 28, minFontSize: 22,
    bold: true, color: "#FFFFFFFF", align: "left", autoSize: true, wrap: false },
  { kind: "compass", x: 476, y: 19, width: 44, height: 44 },
  { kind: "distance", x: 443, y: 79, width: 110, height: 30, fontSize: 26, minFontSize: 20 },
];
const meteor = { id: "meteor-1", kind: "meteor", title: "Meteor", description: "Chests",
  template: "event_card_v1", zone: "top_center_events", width: 560, height: 128,
  background: "button_pressed", backgroundTint: "#FFFFFFFF", primitives,
  hasTarget: true, targetX: 950, targetY: 61, targetZ: 800,
  hasLocation: true, x: 950, y: 61, z: 800, hasDeadline: true, endsAt: 10000, order: 10 };
const second = { id: "other-1", kind: "other", title: "Other", description: "Reward",
  hasLocation: false, x: 0, y: 0, z: 0, hasDeadline: false, endsAt: 0, order: 5 };
registry.upsert(meteor);
primitives[0].fontSize = 48;
assert.equal(registry.snapshot(1000).events[0].primitives[0].fontSize, 28);
assert.throws(() => registry.upsert({ ...meteor, targetX: Number.NaN }), /target/);
assert.throws(() => registry.upsert({ ...meteor, hasTarget: false }), /target/);
assert.throws(() => registry.upsert({ ...meteor, primitives: [{ ...primitives[0], x: 550 }] }), /layout/);
assert.throws(() => registry.upsert({ ...meteor, primitives: [{ ...primitives[0], color: "red" }] }), /layout/);
registry.upsert(second);
assert.deepEqual(registry.snapshot(1000).events.map(event => event.id), ["other-1", "meteor-1"]);
registry.upsert({ ...meteor, description: "Opened" });
assert.equal(registry.snapshot(1000).events.find(event => event.id === "meteor-1").description, "Opened");
assert.equal(registry.snapshot(1000).events.length, 2);
registry.remove("meteor-1");
assert.deepEqual(updates.at(-1).events.map(event => event.id), ["other-1"]);
assert.equal(updates.length, 4);
console.log("Concurrent event UI snapshots and independent removal: OK");
