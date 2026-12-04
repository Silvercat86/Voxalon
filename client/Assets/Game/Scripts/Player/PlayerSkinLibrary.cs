using UnityEngine;

public sealed class PlayerSkinMaterials
{
    public Material Base { get; }
    public Material Overlay { get; }
    public bool IsLegacy { get; }

    public PlayerSkinMaterials(Material baseMaterial, Material overlayMaterial, bool isLegacy)
    {
        Base = baseMaterial;
        Overlay = overlayMaterial;
        IsLegacy = isLegacy;
    }

    public void Destroy()
    {
        if (Base != null) Object.Destroy(Base);
        if (Overlay != null) Object.Destroy(Overlay);
    }
}

public static class PlayerSkinLibrary
{
    private const string BaseTemplatePath = "PlayerRendering/PlayerSkin";
    private const string OverlayTemplatePath = "PlayerRendering/PlayerSkinOverlay";

    public static PlayerSkinMaterials Load(string skinResourcePath)
    {
        Material baseTemplate = GameContent.Load<Material>(BaseTemplatePath);
        Material overlayTemplate = GameContent.Load<Material>(OverlayTemplatePath);
        if (baseTemplate == null || overlayTemplate == null)
        {
            Debug.LogError("Player skin material templates are missing in Resources/PlayerRendering");
            return new PlayerSkinMaterials(null, null, false);
        }

        Texture2D skin = GameContent.Load<Texture2D>(skinResourcePath);
        Material baseMaterial = new Material(baseTemplate) { name = $"{skinResourcePath} Base" };
        Material overlayMaterial = new Material(overlayTemplate) { name = $"{skinResourcePath} Overlay" };

        if (skin == null)
        {
            Debug.LogWarning($"Minecraft skin not found at Resources/{skinResourcePath}.png; using fallback color");
            return new PlayerSkinMaterials(baseMaterial, null, false);
        }

        skin.filterMode = FilterMode.Point;
        skin.wrapMode = TextureWrapMode.Clamp;
        ApplyTexture(baseMaterial, skin);
        ApplyTexture(overlayMaterial, skin);
        return new PlayerSkinMaterials(baseMaterial, overlayMaterial, skin.height == 32);
    }

    private static void ApplyTexture(Material material, Texture texture)
    {
        material.mainTexture = texture;
        material.color = Color.white;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
    }
}
