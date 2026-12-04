const assert = require("node:assert/strict");
const { resolveBlockLoot } = require("../dist/block-loot");

assert.deepEqual(resolveBlockLoot(0, () => 0), []);
assert.deepEqual(resolveBlockLoot(1, () => 0), []);
assert.deepEqual(resolveBlockLoot(2, () => 0), [{ itemId: 8, count: 1 }]);
assert.deepEqual(resolveBlockLoot(0x0304, () => 0), [{ itemId: 4, count: 1 }]);
assert.deepEqual(resolveBlockLoot(11, () => 0), []);
assert.deepEqual(resolveBlockLoot(12, () => 0), [{ itemId: 1802, count: 1 }]);
assert.deepEqual(resolveBlockLoot(13, () => 0), [{ itemId: 13, count: 1 }]);
assert.deepEqual(resolveBlockLoot(18, () => 0), [{ itemId: 18, count: 1 }]);
assert.deepEqual(resolveBlockLoot(19, () => 0), [{ itemId: 1805, count: 1 }]);
for (const id of [20, 21, 23, 24, 26, 27, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 41, 42, 43, 44, 45, 46])
  assert.deepEqual(resolveBlockLoot(id, () => 0), [{ itemId: id, count: 1 }]);
for (const id of [6, 22, 25, 28]) {
  assert.deepEqual(resolveBlockLoot(id, () => 0.5), [{ itemId: id, count: 1 }]);
  assert.deepEqual(resolveBlockLoot(id, () => 0.01), [{ itemId: id, count: 1 }, { itemId: 1701, count: 1 }]);
}
assert.deepEqual(resolveBlockLoot(40, () => 0), []);

console.log("Shared data-driven block loot tables: OK");
