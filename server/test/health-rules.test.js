const { applyRegenerationIfEligible } = require("../dist/health-rules");

const state = { health: 18, saturation: 0, lifeState: "alive", lastDamagedAt: 100, lastRegeneratedAt: 100 };
if (applyRegenerationIfEligible(state, 4099) || state.health !== 18)
  throw new Error("Health regenerated before the cooldown");
if (!applyRegenerationIfEligible(state, 4100) || state.health !== 19)
  throw new Error("Health did not regenerate after the cooldown");
if (applyRegenerationIfEligible(state, 5000) || state.health !== 19)
  throw new Error("Health regenerated more than once per interval");
state.health = 18; state.saturation = 2; state.lastDamagedAt = 100; state.lastRegeneratedAt = 100;
if (applyRegenerationIfEligible(state, 2099) || state.health !== 18 || state.saturation !== 2)
  throw new Error("Saturated health regenerated before the fast cooldown");
if (!applyRegenerationIfEligible(state, 2100) || state.health !== 19 || state.saturation !== 1)
  throw new Error("Fast regeneration did not spend saturation");
state.lifeState = "dead"; state.health = 0;
if (applyRegenerationIfEligible(state, 9000)) throw new Error("Dead player regenerated");
console.log("Authoritative health regeneration: OK");
