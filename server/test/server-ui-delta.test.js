const assert = require("node:assert/strict");
const { diffServerUi } = require("../dist/application/server-ui-delta");

const window = (id, text) => ({ id, template: "primitive_canvas", title: id, size: "normal",
  summary: "", items: [], primitives: [{ id: "label", kind: "text", x: 0, y: 0,
    width: 100, height: 30, text, fontSize: 20 }] });
const entry = id => ({ id: `${id}.open`, template: "hud_button", zone: "top_right_actions",
  order: 0, priority: 50, text: id, icon: "", behavior: "navigate", targetWindowId: id,
  recommendedHotkey: "" });
const before = { uiRevision: 12, coins: 3, rootWindowId: "",
  windows: Array.from({ length: 30 }, (_, index) => window(`screen.${index}`, "old")),
  entryPoints: [entry("screen.0")] };

const changed = structuredClone(before);
changed.uiRevision = 13;
changed.windows[17].primitives[0].text = "new";
changed.coins = 4;
changed.openWindowId = "screen.17";
const patch = diffServerUi(before, changed);
assert.equal(patch.baseRevision, 12);
assert.equal(patch.uiRevision, 13);
assert.equal(patch.coins, 4);
assert.equal(patch.openWindowId, "screen.17");
assert.deepEqual(patch.windows, []);
assert.deepEqual(patch.entryPoints, []);
assert.deepEqual(patch.windowPatches.map(value => value.id), ["screen.17"]);
assert.deepEqual(patch.windowPatches[0].primitives.map(value => value.id), ["label"]);
assert.ok(JSON.stringify(patch).length < JSON.stringify(changed).length / 10);

const structural = structuredClone(changed);
structural.uiRevision = 14;
structural.windows[17].primitives.push({ id: "new", kind: "text", x: 0, y: 35,
  width: 100, height: 30, text: "Added", fontSize: 20 });
structural.windows.splice(5, 1);
structural.entryPoints = [entry("screen.17")];
const structuralPatch = diffServerUi(changed, structural);
assert.deepEqual(structuralPatch.windows.map(value => value.id), ["screen.17"]);
assert.deepEqual(structuralPatch.removedWindowIds, ["screen.5"]);
assert.deepEqual(structuralPatch.entryPoints.map(value => value.id), ["screen.17.open"]);
assert.deepEqual(structuralPatch.removedEntryPointIds, ["screen.0.open"]);
const hudBefore = { ...before, hudWidgets: [{ id: "hud.notice", zone: "screen",
  anchor: "top_right", x: -20, y: 20, width: 200, height: 80, order: 0, priority: 50,
  primitives: [{ id: "text", kind: "text", x: 0, y: 0, width: 200, height: 80,
    text: "old", fontSize: 20 }] }] };
const hudAfter = structuredClone(hudBefore);
hudAfter.uiRevision++;
hudAfter.hudWidgets[0].primitives[0].text = "new";
assert.deepEqual(diffServerUi(hudBefore, hudAfter).hudWidgets.map(value => value.id), ["hud.notice"]);
hudAfter.hudWidgets = [];
assert.deepEqual(diffServerUi(hudBefore, hudAfter).removedHudWidgetIds, ["hud.notice"]);
const hintBefore = { ...before, builtInButtons: [{ id: "settings", hotkeyHint: { text: "Tab" } }] };
const hintAfter = structuredClone(hintBefore);
hintAfter.uiRevision++;
hintAfter.builtInButtons[0].hotkeyHint.text = "TAB";
assert.equal(diffServerUi(hintBefore, hintAfter).builtInButtons[0].hotkeyHint.text, "TAB");
assert.equal(diffServerUi(hintAfter, { ...hintAfter, uiRevision: 15 }).builtInButtons, undefined);
console.log("server UI delta contract passed");
