/* eslint-disable no-console */
// Runs the real WebSocket protocol fixture repeatedly.  Unlike furnace:soak,
// every iteration starts a server and uses handshake, open_container,
// container_move, furnace_state, reconnect, concurrent output extraction,
// durable persistence and quarantine invalidation.
const { spawn } = require("node:child_process");
const path = require("node:path");

const seconds = Number.parseInt(process.env.FURNACE_SOAK_SECONDS ?? "1800", 10);
if (!Number.isInteger(seconds) || seconds < 10)
  throw new Error("FURNACE_SOAK_SECONDS>=10 is required");

function runFixture() {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, [path.join("test", "run-suite.js"), "--integration-only"], {
      cwd: path.resolve(__dirname, ".."), env: process.env, stdio: "inherit",
    });
    child.once("error", reject);
    child.once("exit", code => code === 0 ? resolve() : reject(new Error(`network fixture exited ${code}`)));
  });
}

(async () => {
  const deadline = Date.now() + seconds * 1000;
  let iterations = 0;
  do { await runFixture(); iterations++; } while (Date.now() < deadline);
  console.log(`Furnace network soak: ${iterations} repetitions of the fixture-defined real-server WebSocket integration suite; seconds=${seconds}`);
})().catch(error => { console.error(error); process.exitCode = 1; });
