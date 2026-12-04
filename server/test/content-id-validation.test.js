const assert = require("node:assert/strict");
const { claimGlobalContentId } = require("../dist/content-registry");

const ids = new Map();
claimGlobalContentId(ids, 100, "block minecraft:test_block");
assert.throws(
  () => claimGlobalContentId(ids, 100, "item minecraft:test_item"),
  /Duplicate numeric content ID 100: block minecraft:test_block conflicts with item minecraft:test_item/,
);
console.log("Global content numeric ID validation: OK");
