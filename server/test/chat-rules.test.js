const { normalizeChatMessage, isChatRateLimited } = require("../dist/chat-rules");
if (normalizeChatMessage("  Hello  ") !== "Hello" || normalizeChatMessage("\0bad") !== undefined || normalizeChatMessage("x".repeat(257)) !== undefined)
  throw new Error("Chat message validation failed");
if (!isChatRateLimited(1000, 1300) || isChatRateLimited(1000, 1350)) throw new Error("Chat rate limit failed");
console.log("Chat validation and rate limit: OK");
