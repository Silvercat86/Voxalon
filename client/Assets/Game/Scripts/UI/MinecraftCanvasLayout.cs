using UnityEngine;
using UnityEngine.UI;

public static class MinecraftCanvasLayout
{
    public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    public static void Configure(CanvasScaler scaler)
    {
        if (scaler == null) return;
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        // Expand keeps the entire reference canvas visible. The limiting screen axis
        // defines one uniform scale; unusual aspect ratios only gain extra free space.
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referencePixelsPerUnit = 100f;
    }
}
