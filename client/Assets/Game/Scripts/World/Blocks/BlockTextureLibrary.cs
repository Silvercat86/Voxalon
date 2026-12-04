using System.Collections.Generic;
using UnityEngine;

public class BlockTextureLibrary : MonoBehaviour
{
    public static BlockTextureLibrary Instance;

    [Header("Order matters! index = textureId")]
    public List<Texture2D> Textures = new List<Texture2D>();

    public Texture2DArray TextureArray { get; private set; }
    public Texture2DArray ItemTextureArray { get; private set; }
    private readonly Dictionary<string, int> textureIds = new Dictionary<string, int>();
    private readonly Dictionary<string, int> itemTextureIds = new Dictionary<string, int>();

    void Awake()
    {
        Instance = this;
        LoadContentTextures();
        BuildArray();
        BuildItemArray();
        LoadFixedPlainsColors();
    }

    public int ResolveTexture(string key)
    {
        if (textureIds.TryGetValue(key, out int id)) return id;
        Debug.LogError($"Unknown block texture '{key}'; rendering fallback texture layer 0");
        return 0;
    }

    public int ResolveItemTexture(string key)
    {
        if (itemTextureIds.TryGetValue(key, out int id)) return id;
        Debug.LogError($"Unknown item texture '{key}'; rendering fallback texture layer 0");
        return 0;
    }

    private void LoadContentTextures()
    {
        var loaded = new Dictionary<string, Texture2D>();
        LoadGeneratedChestTextures(loaded);
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        foreach (string key in block.textures)
        {
            if (key == "air" || loaded.ContainsKey(key)) continue;
            Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Block/{key}");
            if (texture != null) loaded[key] = texture;
        }
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (block.upperTextures == null) continue;
            foreach (string key in block.upperTextures)
            {
                if (string.IsNullOrEmpty(key) || loaded.ContainsKey(key)) continue;
                Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Block/{key}");
                if (texture != null) loaded[key] = texture;
            }
        }
        foreach (MinecraftModelDatabase.Model model in MinecraftModelDatabase.All)
        {
            if (model.textureValues == null) continue;
            foreach (string resource in model.textureValues)
            {
                string key = TextureKey(resource, "block/");
                if (string.IsNullOrEmpty(key) || loaded.ContainsKey(key)) continue;
                Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Block/{key}");
                if (texture != null) loaded[key] = texture;
            }
        }
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (block.overlays == null) continue;
            foreach (string key in block.overlays)
            {
                if (string.IsNullOrEmpty(key) || loaded.ContainsKey(key)) continue;
                Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Block/{key}");
                if (texture != null) loaded[key] = texture;
            }
        }

        int size = 16;
        foreach (Texture2D texture in loaded.Values) { size = texture.width; break; }
        var transparent = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Generated Air Texture",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        transparent.SetPixels(new Color[size * size]);
        transparent.Apply(false, false);

        var compiled = new List<Texture2D> { transparent };
        textureIds.Clear();
        textureIds["air"] = 0;
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        foreach (string key in block.textures)
        {
            if (textureIds.ContainsKey(key)) continue;
            if (!loaded.TryGetValue(key, out Texture2D texture))
            {
                Debug.LogError($"Missing block texture in content pack: {key}");
                textureIds[key] = 0;
                continue;
            }
            textureIds[key] = compiled.Count;
            compiled.Add(texture);
        }
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (block.upperTextures == null) continue;
            foreach (string key in block.upperTextures)
            {
                if (string.IsNullOrEmpty(key) || textureIds.ContainsKey(key)) continue;
                if (!loaded.TryGetValue(key, out Texture2D texture))
                {
                    Debug.LogError($"Missing upper block texture in content pack: {key}");
                    textureIds[key] = 0;
                    continue;
                }
                textureIds[key] = compiled.Count;
                compiled.Add(texture);
            }
        }
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (block.overlays == null) continue;
            foreach (string key in block.overlays)
            {
                if (string.IsNullOrEmpty(key) || textureIds.ContainsKey(key)) continue;
                if (!loaded.TryGetValue(key, out Texture2D texture))
                {
                    Debug.LogError($"Missing block overlay texture in content pack: {key}");
                    continue;
                }
                textureIds[key] = compiled.Count;
                compiled.Add(texture);
            }
        }
        foreach (string key in loaded.Keys)
        {
            if (textureIds.ContainsKey(key)) continue;
            textureIds[key] = compiled.Count;
            compiled.Add(loaded[key]);
        }
        Textures = compiled;
    }

    private static void LoadGeneratedChestTextures(Dictionary<string, Texture2D> loaded)
    {
        Texture2D atlas = GameContent.Load<Texture2D>(
            "Content/MinecraftData/assets/minecraft/textures/entity/chest/normal");
        if (atlas == null) return;
        Texture2D readable = ReadableCopy(atlas);
        loaded["chest_top"] = CropAndScale(readable, 14, 0, 14, 14);
        loaded["chest_bottom"] = CropAndScale(readable, 28, 19, 14, 14);
        loaded["chest_side"] = BuildChestSide(readable, 0);
        loaded["chest_front"] = BuildChestSide(readable, 14);
        loaded["chest_back"] = BuildChestSide(readable, 42);
        Destroy(readable);
    }

    private static Texture2D ReadableCopy(Texture2D source)
    {
        RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        Graphics.Blit(source, target);
        RenderTexture.active = target;
        var result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        result.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        result.Apply(false, false);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        return result;
    }

    private static Texture2D CropAndScale(Texture2D source, int x, int top, int width, int height)
    {
        var result = NewGeneratedTexture();
        for (int row = 0; row < 16; row++)
        for (int column = 0; column < 16; column++)
        {
            int sourceX = x + column * width / 16;
            int sourceY = source.height - 1 - (top + row * height / 16);
            result.SetPixel(column, 15 - row, source.GetPixel(sourceX, sourceY));
        }
        result.Apply(false, false);
        return result;
    }

    private static Texture2D BuildChestSide(Texture2D source, int sourceX)
    {
        var result = NewGeneratedTexture();
        for (int row = 0; row < 16; row++)
        for (int column = 0; column < 16; column++)
        {
            int x = sourceX + column * 14 / 16;
            int top = row < 5 ? 14 + row : row == 5 ? 18 : 33 + row - 6;
            result.SetPixel(column, 15 - row, source.GetPixel(x, source.height - 1 - top));
        }
        result.Apply(false, false);
        return result;
    }

    private static Texture2D NewGeneratedTexture() => new Texture2D(16, 16, TextureFormat.RGBA32, false)
    {
        filterMode = FilterMode.Point,
        wrapMode = TextureWrapMode.Clamp
    };

    private static string TextureKey(string resource, string prefix)
    {
        const string minecraft = "minecraft:";
        if (string.IsNullOrEmpty(resource) || !resource.StartsWith(minecraft + prefix, System.StringComparison.OrdinalIgnoreCase)) return "";
        return resource.Substring((minecraft + prefix).Length);
    }

    private static void LoadFixedPlainsColors()
    {
        Texture2D grass = GameContent.Load<Texture2D>("Content/Colormap/grass");
        Texture2D foliage = GameContent.Load<Texture2D>("Content/Colormap/foliage");
        Color grassColor = SampleMinecraftColormap(grass, 0.8f, 0.4f, new Color32(112, 165, 28, 255));
        Color foliageColor = SampleMinecraftColormap(foliage, 0.8f, 0.4f, new Color32(94, 149, 22, 255));
        Shader.SetGlobalColor("_GrassTint", grassColor);
        Shader.SetGlobalColor("_FoliageTint", foliageColor);
        Debug.Log($"[BiomeTint] fixed plains grass=#{ColorUtility.ToHtmlStringRGB(grassColor)} foliage=#{ColorUtility.ToHtmlStringRGB(foliageColor)}");
    }

    private static Color SampleMinecraftColormap(Texture2D map, float temperature, float downfall, Color fallback)
    {
        if (map == null || map.width < 256 || map.height < 256) return fallback;
        float humidity = Mathf.Clamp01(downfall) * Mathf.Clamp01(temperature);
        int x = Mathf.Clamp((int)((1f - Mathf.Clamp01(temperature)) * 255f), 0, 255);
        int minecraftY = Mathf.Clamp((int)((1f - humidity) * 255f), 0, 255);
        return map.GetPixel(x, map.height - 1 - minecraftY);
    }

    void BuildArray()
    {
        Debug.Log("Building Texture Array from " + Textures.Count + " textures.");
        TextureArray = BuildTextureArray(Textures);
    }

    private void BuildItemArray()
    {
        var textures = new List<Texture2D>();
        itemTextureIds.Clear();
        foreach (ItemContentDefinition item in ContentCatalog.Document.items)
        {
            if (string.IsNullOrEmpty(item.icon) || itemTextureIds.ContainsKey(item.icon)) continue;
            Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Item/{item.icon}");
            if (texture == null)
            {
                Debug.LogError($"Missing item texture in content pack: {item.icon}");
                continue;
            }
            itemTextureIds[item.icon] = textures.Count;
            textures.Add(texture);
        }
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (string.IsNullOrEmpty(block.icon) || itemTextureIds.ContainsKey(block.icon)) continue;
            Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Item/{block.icon}");
            if (texture == null)
            {
                Debug.LogError($"Missing block item texture in content pack: {block.icon}");
                continue;
            }
            itemTextureIds[block.icon] = textures.Count;
            textures.Add(texture);
        }
        foreach (MinecraftModelDatabase.Model model in MinecraftModelDatabase.All)
        {
            if (model.textureValues == null) continue;
            foreach (string resource in model.textureValues)
            {
                string key = TextureKey(resource, "item/");
                if (string.IsNullOrEmpty(key) || itemTextureIds.ContainsKey(key)) continue;
                Texture2D texture = GameContent.Load<Texture2D>($"Content/Textures/Item/{key}");
                if (texture == null) continue;
                itemTextureIds[key] = textures.Count;
                textures.Add(texture);
            }
        }

        if (textures.Count > 0) ItemTextureArray = BuildTextureArray(textures);
    }

    static Texture2DArray BuildTextureArray(List<Texture2D> textures)
    {
        if (textures == null || textures.Count == 0)
        {
            Debug.LogError("Texture list is empty");
            return null;
        }

        int size = textures[0].width;
        int layers = textures.Count;

        Texture2DArray array = new Texture2DArray(
            size,
            size,
            layers,
            TextureFormat.RGBA32,
            false // mipmaps OFF
        );

        for (int i = 0; i < layers; i++)
        {
            Texture2D tex = textures[i];

            if (tex.width != size || tex.height != size)
                continue;

            array.SetPixels(tex.GetPixels(), i);
        }

        array.Apply(false, true);


        array.filterMode = FilterMode.Point;
        array.wrapMode = TextureWrapMode.Clamp;
        array.anisoLevel = 0;

        Debug.Log(
    $"[TextureArray] created: size={array.width} layers={array.depth} format={array.format}"
);


        return array;
    }

}

/// <summary>
/// Builds the small block mesh used by first-person hands and other non-chunk displays.
/// Its UV channels intentionally match Chunk and BlocksNew.shader.
/// </summary>
public static class BlockDisplayMeshBuilder
{
    private static readonly Vector2[] QuadUv =
    {
        new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1)
    };

    public static bool Build(GameObject target, Items block)
    {
        if (target == null || !BlockRegistry.Types.TryGetValue(block, out BlockType blockType)) return false;
        MeshFilter meshFilter = target.GetComponent<MeshFilter>();
        if (meshFilter == null) return false;

        var vertices = new List<Vector3>(24);
        var triangles = new List<int>(36);
        var uv = new List<Vector2>(24);
        var uv2 = new List<Vector2>(24);
        var uv3 = new List<Vector2>(24);
        var colors = new List<Color>(24);
        Vector3[] verts = blockType.Verts[0];

        for (int face = 0; face < 6; face++)
        {
            int vertexIndex = vertices.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                vertices.Add(verts[VoxelData.VoxelTris[face, corner]] - Vector3.one * 0.5f);
                uv.Add(QuadUv[corner]);
                uv2.Add(new Vector2(blockType.FaceTextures[0][face], blockType.FaceTints[0][face]));
                uv3.Add(new Vector2(blockType.FaceOverlayTextures[0][face] + 1,
                    blockType.FaceOverlayTints[0][face]));
                colors.Add(new Color(1f, 1f, 1f, -1f));
            }

            triangles.Add(vertexIndex);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 3);
        }

        Mesh mesh = meshFilter.mesh;
        if (mesh == null)
        {
            mesh = new Mesh { name = "Block Display Mesh" };
            meshFilter.mesh = mesh;
        }
        else mesh.Clear();

        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uv);
        mesh.SetUVs(1, uv2);
        mesh.SetUVs(2, uv3);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        BindTextureArray(target.GetComponent<MeshRenderer>());
        return true;
    }

    public static void BindTextureArray(MeshRenderer renderer)
    {
        if (renderer == null || BlockTextureLibrary.Instance == null ||
            BlockTextureLibrary.Instance.TextureArray == null) return;
        var properties = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(properties);
        properties.SetTexture("_BlockTex", BlockTextureLibrary.Instance.TextureArray);
        renderer.SetPropertyBlock(properties);
    }
}

public static class ItemHandRendering
{
    private static Material material;

    public static void Apply(GameObject target)
    {
        if (target == null || !target.TryGetComponent(out MeshRenderer renderer)) return;
        if (material == null)
        {
            material = GameContent.Load<Material>("Materials/Item Voxel Unlit");
            if (material == null)
            {
                Debug.LogError("Resources/Materials/Item Voxel Unlit material is missing.");
                return;
            }
        }

        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }
}
