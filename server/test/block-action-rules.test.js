const {
  blockIntersectsAnyPlayer,
  isBlockActionRateLimited,
  isNewerSequence,
  minimumAcceptedBreakDurationMs,
} = require("../dist/block-action-rules");

if (!isBlockActionRateLimited(100, 120, 25)) throw new Error("Expected action rate limit");
if (isBlockActionRateLimited(100, 125, 25)) throw new Error("Boundary action must be accepted");
if (!isNewerSequence(11, 10)) throw new Error("New sequence must be accepted");
if (isNewerSequence(10, 10)) throw new Error("Duplicate sequence must be rejected");
if (isNewerSequence(9, 10)) throw new Error("Stale sequence must be rejected");
if (!isNewerSequence(0, 0xffffffff)) throw new Error("Sequence wrap must be accepted");
if (minimumAcceptedBreakDurationMs(1000) !== 800) throw new Error("Expected 20% early break tolerance");
if (minimumAcceptedBreakDurationMs(1000, -1) !== 1000) throw new Error("Negative tolerance must be clamped");
if (minimumAcceptedBreakDurationMs(1000, 2) !== 0) throw new Error("Excess tolerance must be clamped");

const block = { x: 4, y: 10, z: 7 };
if (!blockIntersectsAnyPlayer(block, [{ x: 4.5, y: 10, z: 7.5 }]))
  throw new Error("Expected player/block collision");
if (blockIntersectsAnyPlayer(block, [{ x: 6, y: 10, z: 7.5 }]))
  throw new Error("Unexpected distant player collision");

console.log("Block action rate-limit and collision rules: OK");
