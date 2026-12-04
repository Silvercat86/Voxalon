const assert = require("node:assert/strict");
const { spawn } = require("node:child_process");
const { generateKeyPairSync } = require("node:crypto");
const { createServer } = require("node:net");
const { mkdtemp, writeFile, rm } = require("node:fs/promises");
const { tmpdir } = require("node:os");
const path = require("node:path");

async function reservePort() {
  const listener = createServer();
  await new Promise((resolve, reject) => listener.listen(0, "127.0.0.1", error => error ? reject(error) : resolve()));
  const port = listener.address().port;
  await new Promise(resolve => listener.close(resolve));
  return port;
}

(async () => {
  const temporary = await mkdtemp(path.join(tmpdir(), "voxalon-identity-ui-"));
  const port = await reservePort();
  const keys = generateKeyPairSync("ed25519", {
    privateKeyEncoding: { type: "pkcs8", format: "pem" },
    publicKeyEncoding: { type: "spki", format: "pem" },
  });
  const privateKey = path.join(temporary, "private.pem"), publicKey = path.join(temporary, "public.pem");
  await writeFile(privateKey, keys.privateKey);
  await writeFile(publicKey, keys.publicKey);
  const identity = spawn(process.execPath, [path.join(__dirname, "..", "dist", "identity-service.js")], {
    cwd: path.join(__dirname, ".."),
    env: { ...process.env, PORT: String(port), IDENTITY_PRIVATE_KEY_PATH: privateKey,
      IDENTITY_PUBLIC_KEY_PATH: publicKey, IDENTITY_PROFILE_PATH: path.join(temporary, "profiles.json"),
      IDENTITY_SERVER_SELECTION_MODE: "select", GAME_SERVER_ID: "local-test",
      GAME_WEBSOCKET_URL: "ws://127.0.0.1:3000", CONTROL_PLANE_URL: "",
      CONTROL_PLANE_IDENTITY_SERVICE_TOKEN: "" },
    stdio: "ignore",
  });
  const base = `http://127.0.0.1:${port}`;
  const refresh = async body => {
    const response = await fetch(`${base}/v1/ui/refresh`, {
      method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(body),
    });
    return { status: response.status, body: await response.json() };
  };
  try {
    let ready = false;
    for (let attempt = 0; attempt < 80; attempt++) {
      try { ready = (await fetch(`${base}/readyz`)).ok; }
      catch { await new Promise(resolve => setTimeout(resolve, 50)); }
      if (ready) break;
    }
    assert.ok(ready, "Identity Service did not become ready");
    const response = await fetch(`${base}/v1/servers?clientVersion=0.1.0&uiVersion=1`);
    assert.equal(response.status, 200);
    const initial = await response.json();
    assert.equal(initial.launchMode, "select");
    assert.equal(initial.serverSelectorWindow.id, "identity.server_selector");
    assert.equal(initial.serverSelectorWindow.primitives.find(p => p.id === "identity.servers.mode.0").asset,
      "button_pressed");
    assert.equal(initial.serverSelectorWindow.primitives.find(p => p.id === "identity.servers.mode.1").asset,
      "button");
    const input = { clientVersion: "0.1.0", uiVersion: 1,
      windowId: initial.serverSelectorWindow.id, revision: initial.uiRevision,
      uiState: initial.uiState, actionId: "identity.mode.1", selection: "survival" };
    const selected = await refresh(input);
    assert.equal(selected.status, 200);
    assert.equal(selected.body.changed, true);
    assert.equal(selected.body.window.id, input.windowId);
    assert.equal(selected.body.window.primitives.find(p => p.id === "identity.servers.mode.0").asset,
      "button");
    assert.equal(selected.body.window.primitives.find(p => p.id === "identity.servers.mode.1").asset,
      "button_pressed");
    assert.equal(selected.body.window.primitives.find(p => p.id === "identity.servers.mode.1").enabled,
      false);
    const unchanged = await refresh({ ...input, revision: selected.body.uiRevision,
      uiState: selected.body.uiState, actionId: "", selection: "" });
    assert.equal(unchanged.status, 200);
    assert.equal(unchanged.body.changed, false);
    assert.equal(unchanged.body.window, undefined);
    assert.equal((await refresh({ ...input, uiState: input.uiState + "x" })).status, 400);
    assert.equal((await refresh({ ...input, actionId: "unknown.action" })).status, 400);
    console.log("Identity HTTP UI refresh and mode tabs: OK");
  } finally {
    identity.kill();
    await new Promise(resolve => identity.once("exit", resolve));
    await rm(temporary, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
