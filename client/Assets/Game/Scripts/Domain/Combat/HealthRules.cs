using System;

public enum DamageType
{
    Physical,
    Fire,
    Magic,
    Thorns
}

public static class HealthRules
{
    public static bool IsDamageCooldownReady(float now, float lastDamageAt, float cooldown) =>
        cooldown <= 0f || now - lastDamageAt > cooldown;

    public static int AppliedDamage(int incomingDamage, int armor, DamageType type)
    {
        if (incomingDamage <= 0) return 0;
        int reduction = type == DamageType.Physical ? Math.Max(0, armor) / 5 : 0;
        return Math.Max(1, incomingDamage - reduction);
    }

    public static int ClampHealth(int health, int baseMaximum, int bonusMaximum) =>
        Math.Max(0, Math.Min(health, Math.Max(1, baseMaximum + Math.Max(0, bonusMaximum))));
}
