const { applyPublicCors } = require("../dist/public-cors");

const headers = new Map();
applyPublicCors({ setHeader(name, value) { headers.set(name.toLowerCase(), value); } });

if (headers.get("access-control-allow-origin") !== "*")
  throw new Error("Public API must allow every browser origin");
if (headers.get("access-control-allow-headers") !== "Authorization, Content-Type")
  throw new Error("Public API CORS headers do not allow bearer authentication");
if (headers.get("access-control-allow-methods") !== "GET, POST, OPTIONS")
  throw new Error("Public API CORS methods are incomplete");

console.log("Public browser CORS policy: OK");
