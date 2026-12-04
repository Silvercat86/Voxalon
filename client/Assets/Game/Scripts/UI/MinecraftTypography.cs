using TMPro;
using UnityEngine;

/// <summary>Central font roles for runtime-created game UI.</summary>
public static class MinecraftTypography
{
    private const string BodyPath = "Fonts/Minecraft/Exo2-Medium SDF";
    private const string EmphasisPath = "Fonts/Minecraft/Exo2-SemiBold SDF";
    private const string StrongPath = "Fonts/Minecraft/Exo2-Bold SDF";
    private const string AccentPath = StrongPath;

    private static TMP_FontAsset body;
    private static TMP_FontAsset emphasis;
    private static TMP_FontAsset strong;
    private static TMP_FontAsset accent;

    public static void ApplyBody(TMP_Text text) => Apply(text, ref body, BodyPath);
    public static void ApplyEmphasis(TMP_Text text) => Apply(text, ref emphasis, EmphasisPath);
    public static void ApplyStrong(TMP_Text text) => Apply(text, ref strong, StrongPath);
    public static void ApplyAccent(TMP_Text text) => Apply(text, ref accent, AccentPath);

    private static void Apply(TMP_Text text, ref TMP_FontAsset cached, string resourcePath)
    {
        if (text == null) return;
        if (cached == null) cached = GameContent.Load<TMP_FontAsset>(resourcePath);
        if (cached != null)
        {
            text.font = cached;
            text.fontWeight = FontWeight.Regular;
        }
    }
}
