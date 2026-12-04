const { mkdtempSync, readFileSync, rmSync } = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { GuestIdentityStore } = require("../dist/guest-identity-store");

(async () => {
  const root = mkdtempSync(path.join(os.tmpdir(), "guest-identities-"));
  try {
    const file = path.join(root, "identities.json");
    const first = new GuestIdentityStore(file);
    await first.load();
    const credentials = await first.create();
    if (!first.authenticate(credentials)) throw new Error("Fresh credentials were rejected");
    if (first.authenticate({ playerId: credentials.playerId, guestToken: `${credentials.guestToken}x` }))
      throw new Error("Modified guest token was accepted");
    if (readFileSync(file, "utf8").includes(credentials.guestToken))
      throw new Error("Raw guest token was persisted");
    const reloaded = new GuestIdentityStore(file);
    await reloaded.load();
    if (!reloaded.authenticate(credentials)) throw new Error("Stored credentials were not restored");
    console.log("Guest identity issuance, hashing and reload: OK");
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
