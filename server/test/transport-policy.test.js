const { readTransportPolicy } = require("../dist/transport-policy");

const policy = readTransportPolicy({ MAX_WS_MESSAGE_BYTES: "4096" });
if (policy.maximumMessageBytes !== 4096)
  throw new Error("WebSocket message size policy failed");
for (const environment of [ { MAX_WS_MESSAGE_BYTES: "100" }, { MAX_WS_MESSAGE_BYTES: "nope" } ]) {
  let rejected = false;
  try { readTransportPolicy(environment); } catch { rejected = true; }
  if (!rejected) throw new Error("Invalid transport configuration was accepted");
}
console.log("WebSocket size policy: OK");
