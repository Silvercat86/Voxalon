import type { ToolCategory } from "./content-registry";

export interface MiningBlockDefinition {
  breakTime: number;
  requiredTool?: ToolCategory;
  effectiveTool?: ToolCategory;
  requiredMiningLevel?: number;
}

export interface MiningItemDefinition {
  tool?: ToolCategory;
  miningSpeed?: number;
  miningLevel?: number;
  efficiencyLevel?: number;
}

export interface MiningRuleResult {
  canHarvestLoot: boolean;
  isEffectiveTool: boolean;
  requiredBreakDuration: number;
}

export function resolveMiningRule(block: MiningBlockDefinition, heldItem: MiningItemDefinition = {}): MiningRuleResult {
  if (block.breakTime <= 0)
    return { canHarvestLoot: false, isEffectiveTool: false, requiredBreakDuration: Number.POSITIVE_INFINITY };

  const isEffectiveTool = block.effectiveTool !== undefined && heldItem.tool === block.effectiveTool;
  const canHarvestLoot = block.requiredTool === undefined ||
    (heldItem.tool === block.requiredTool && (heldItem.miningLevel ?? 0) >= (block.requiredMiningLevel ?? 0));
  const efficiency = Number.isInteger(heldItem.efficiencyLevel) &&
    (heldItem.efficiencyLevel ?? 0) >= 1 && (heldItem.efficiencyLevel ?? 0) <= 5
    ? heldItem.efficiencyLevel! : 0;
  const speed = isEffectiveTool ? Math.max(1, heldItem.miningSpeed ?? 1) +
    (efficiency > 0 ? efficiency * efficiency + 1 : 0) : 1;
  return { canHarvestLoot, isEffectiveTool, requiredBreakDuration: block.breakTime / speed };
}
