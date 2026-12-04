const { canPerformLivingAction } = require("../dist/life-state-rules");
if (!canPerformLivingAction("alive") || canPerformLivingAction("dead"))
  throw new Error("Living-action gate failed");
console.log("Life-state action gate: OK");
