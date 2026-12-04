using System;

public readonly struct MiningBlockDefinition
{
    public readonly float BreakTime;
    public readonly ToolCategory RequiredTool;
    public readonly ToolCategory EffectiveTool;
    public readonly int RequiredMiningLevel;

    public MiningBlockDefinition(float breakTime, ToolCategory requiredTool, ToolCategory effectiveTool,
        int requiredMiningLevel)
    {
        BreakTime = breakTime;
        RequiredTool = requiredTool;
        EffectiveTool = effectiveTool;
        RequiredMiningLevel = requiredMiningLevel;
    }
}

public readonly struct MiningItemDefinition
{
    public readonly ToolCategory Tool;
    public readonly float MiningSpeed;
    public readonly int MiningLevel;
    public readonly int EfficiencyLevel;

    public MiningItemDefinition(ToolCategory tool, float miningSpeed, int miningLevel, int efficiencyLevel = 0)
    {
        Tool = tool;
        MiningSpeed = miningSpeed;
        MiningLevel = miningLevel;
        EfficiencyLevel = efficiencyLevel;
    }
}

public readonly struct MiningRuleResult
{
    public readonly bool CanHarvestLoot;
    public readonly bool IsEffectiveTool;
    public readonly float RequiredBreakDuration;

    public MiningRuleResult(bool canHarvestLoot, bool isEffectiveTool, float requiredBreakDuration)
    {
        CanHarvestLoot = canHarvestLoot;
        IsEffectiveTool = isEffectiveTool;
        RequiredBreakDuration = requiredBreakDuration;
    }
}

public static class MiningRules
{
    public static float MinimumAcceptedDuration(float requiredDuration, float earlyTolerance = .5f)
    {
        if (float.IsNaN(requiredDuration) || float.IsInfinity(requiredDuration)) return float.PositiveInfinity;
        return Math.Max(0f, requiredDuration * (1f - Math.Max(0f, Math.Min(1f, earlyTolerance))));
    }

    public static MiningRuleResult Resolve(MiningBlockDefinition block, MiningItemDefinition heldItem)
    {
        if (block.BreakTime <= 0f)
            return new MiningRuleResult(false, false, float.PositiveInfinity);

        bool isEffectiveTool = block.EffectiveTool != ToolCategory.None && heldItem.Tool == block.EffectiveTool;
        bool canHarvestLoot = block.RequiredTool == ToolCategory.None ||
            (heldItem.Tool == block.RequiredTool && heldItem.MiningLevel >= block.RequiredMiningLevel);
        int efficiency = heldItem.EfficiencyLevel >= 1 && heldItem.EfficiencyLevel <= 5
            ? heldItem.EfficiencyLevel : 0;
        float speed = isEffectiveTool ? Math.Max(1f, heldItem.MiningSpeed) +
            (efficiency > 0 ? efficiency * efficiency + 1 : 0) : 1f;
        return new MiningRuleResult(canHarvestLoot, isEffectiveTool, block.BreakTime / speed);
    }
}
