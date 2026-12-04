using UnityEngine;

/// <summary>Small stateful interaction target used by the geometry client game sample.</summary>
public sealed class GeometryPlaygroundSwitch : MonoBehaviour
{
    [SerializeField] private Renderer targetRenderer;
    [SerializeField] private Color inactiveColor = new Color(.85f, .24f, .16f, 1f);
    [SerializeField] private Color activeColor = new Color(.18f, .82f, .45f, 1f);
    private bool isActive;
    private MaterialPropertyBlock propertyBlock;

    private void Awake()
    {
        if (targetRenderer == null) targetRenderer = GetComponent<Renderer>();
        propertyBlock = new MaterialPropertyBlock();
        ApplyColor();
    }

    public void Toggle()
    {
        isActive = !isActive;
        ApplyColor();
    }

    private void ApplyColor()
    {
        if (targetRenderer == null) return;
        targetRenderer.GetPropertyBlock(propertyBlock);
        Color color = isActive ? activeColor : inactiveColor;
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_Color", color);
        propertyBlock.SetColor("_EmissionColor", color * (isActive ? .45f : .12f));
        targetRenderer.SetPropertyBlock(propertyBlock);
    }
}
