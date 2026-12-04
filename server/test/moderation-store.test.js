const { mkdtempSync, rmSync, writeFileSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { ModerationStore } = require("../dist/moderation-store");

const root = mkdtempSync(path.join(os.tmpdir(), "moderation-store-"));
try {
  const file = path.join(root, "nested", "moderation.json");
  const first = new ModerationStore(file);
  first.set("player-a", "mute");
  first.set("player-b", "ban");
  const restored = new ModerationStore(file);
  if (!restored.isMuted("player-a") || !restored.isBanned("player-b"))
    throw new Error("Moderation actions were not persisted");
  restored.set("player-a", "unmute");
  restored.set("player-b", "unban");
  const cleared = new ModerationStore(file);
  if (cleared.isMuted("player-a") || cleared.isBanned("player-b"))
    throw new Error("Moderation reversals were not persisted");

  const damaged = path.join(root, "damaged.json");
  writeFileSync(damaged, "not-json");
  if (new ModerationStore(damaged).isBanned("player-a"))
    throw new Error("Damaged moderation file produced a record");
  console.log("Moderation persistence and damaged-file recovery: OK");
} finally {
  rmSync(root, { recursive: true, force: true });
}
