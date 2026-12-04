using UnityEngine;

/// <summary>Small shared runtime-generated UI primitives for common Unity controls.</summary>
public static class ClientGameUiShapeCache
{
    private static Sprite circle;
    public static Sprite Circle => circle != null ? circle : circle = CreateCircle(64);

    private static Sprite CreateCircle(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        float center = (size - 1) * .5f;
        float radius = size * .5f - 1f;
        float feather = 1.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float distance = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
            byte alpha = (byte)(Mathf.Clamp01((radius - distance + feather) / feather) * 255f);
            pixels[y * size + x] = new Color32(255, 255, 255, alpha);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), size,
            0, SpriteMeshType.FullRect);
    }
}
