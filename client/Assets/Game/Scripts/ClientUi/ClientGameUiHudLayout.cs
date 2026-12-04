using UnityEngine;

public enum HudGrowthDirection : byte { Up, Down, Left, Right }

public static class HudRectPlacement
{
    public static Vector2 AnchorPoint(string value)
    {
        switch (value)
        {
            case "top_center": return new Vector2(.5f, 1f);
            case "top_right": return Vector2.one;
            case "center_left": return new Vector2(0f, .5f);
            case "center": return new Vector2(.5f, .5f);
            case "center_right": return new Vector2(1f, .5f);
            case "bottom_left": return Vector2.zero;
            case "bottom_center": return new Vector2(.5f, 0f);
            case "bottom_right": return Vector2.one;
            default: return new Vector2(0f, 1f);
        }
    }

    public static void Place(RectTransform rect, float x, float y, float width, float height,
        string anchor, string pivot)
    {
        rect.anchorMin = rect.anchorMax = AnchorPoint(anchor);
        rect.pivot = AnchorPoint(pivot ?? anchor);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }
}
