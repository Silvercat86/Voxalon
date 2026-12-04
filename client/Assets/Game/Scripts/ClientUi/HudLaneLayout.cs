using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Places children from a fixed anchor in one direction without server-provided coordinates.</summary>
public sealed class HudLaneLayout : MonoBehaviour
{
    [SerializeField] private HudGrowthDirection direction;
    [SerializeField] private float spacing = 12f;
    [SerializeField, Range(0f, 1f)] private float crossAlignment = .5f;
    private readonly List<RectTransform> children = new List<RectTransform>();
    private bool dirty = true;

    public void Configure(HudGrowthDirection growthDirection, float childSpacing, float childCrossAlignment = .5f)
    {
        direction = growthDirection;
        spacing = Mathf.Max(0f, childSpacing);
        crossAlignment = Mathf.Clamp01(childCrossAlignment);
        Rebuild();
    }

    public void Rebuild()
    {
        children.Clear();
        for (int index = 0; index < transform.childCount; index++)
        {
            if (transform.GetChild(index) is RectTransform child && child.gameObject.activeSelf)
                children.Add(child);
        }
        children.Sort(Compare);
        float cursor = 0f;
        foreach (RectTransform child in children)
        {
            Vector2 size = child.sizeDelta;
            if (size.x <= 0f) size.x = LayoutUtility.GetPreferredWidth(child);
            if (size.y <= 0f) size.y = LayoutUtility.GetPreferredHeight(child);
            child.anchorMin = child.anchorMax = PivotFor(direction, crossAlignment);
            child.pivot = PivotFor(direction, crossAlignment);
            child.anchoredPosition = PositionFor(direction, cursor);
            cursor += (direction == HudGrowthDirection.Left || direction == HudGrowthDirection.Right ? size.x : size.y) + spacing;
        }
        dirty = false;
    }

    public void MarkDirty() => dirty = true;
    private void OnEnable() => dirty = true;
    private void OnTransformChildrenChanged() => dirty = true;
    private void OnRectTransformDimensionsChange() => dirty = true;
    private void LateUpdate() { if (dirty) Rebuild(); }

    private static int Compare(RectTransform left, RectTransform right)
    {
        HudElementLayout a = left.GetComponent<HudElementLayout>();
        HudElementLayout b = right.GetComponent<HudElementLayout>();
        int order = (a?.Order ?? 0).CompareTo(b?.Order ?? 0);
        if (order != 0) return order;
        int priority = (b?.Priority ?? 0).CompareTo(a?.Priority ?? 0);
        return priority != 0 ? priority : string.CompareOrdinal(a?.StableId, b?.StableId);
    }

    private static Vector2 PivotFor(HudGrowthDirection value, float cross) => value switch
    {
        HudGrowthDirection.Up => new Vector2(cross, 0f),
        HudGrowthDirection.Down => new Vector2(cross, 1f),
        HudGrowthDirection.Left => new Vector2(1f, cross),
        _ => new Vector2(0f, cross),
    };

    private static Vector2 PositionFor(HudGrowthDirection value, float cursor) => value switch
    {
        HudGrowthDirection.Up => new Vector2(0f, cursor),
        HudGrowthDirection.Down => new Vector2(0f, -cursor),
        HudGrowthDirection.Left => new Vector2(-cursor, 0f),
        _ => new Vector2(cursor, 0f),
    };
}
