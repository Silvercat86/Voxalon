#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed class MinecraftItemGraphic : MaskableGraphic
{
    private const string ChildName = "__MinecraftItemGraphic";
    private const string GlintChildName = "__EnchantmentGlint";
    private sealed class BakedModel
    {
        public readonly List<UIVertex> Vertices = new List<UIVertex>(24);
        public readonly List<int> Indices = new List<int>(36);
    }

    private static readonly Dictionary<Items, BakedModel> Cache = new Dictionary<Items, BakedModel>();
    private static Material sharedMaterial;
    private static Material sharedGlintMaterial;
    private Items item;
    private bool glintOverlay;
    private MinecraftItemGraphic glintGraphic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        Cache.Clear();
        sharedMaterial = null;
        sharedGlintMaterial = null;
    }

    public override Texture mainTexture => Texture2D.whiteTexture;

    public static void Apply(RawImage rawImage, Items value, Color color)
    {
        Apply(rawImage, value, false, color);
    }

    public static void Apply(RawImage rawImage, Items value, bool enchanted, Color color)
    {
        if (rawImage == null) return;
        MinecraftItemGraphic graphic = GetOrCreate(rawImage);
        if (graphic == null) return;
        rawImage.enabled = false;
        graphic.enabled = true;
        graphic.color = color;
        graphic.SetItem(value);
        graphic.SetEnchanted(enchanted);
    }

    public static void Apply(RawImage rawImage, Items value, ItemComponents components, Color color)
    {
        Apply(rawImage, value, ItemEnchantmentGlint.HasGlint(components), color);
    }

    public static void Apply(RawImage rawImage, InventoryItem value, Color color)
    {
        if (rawImage == null) return;
        if (value == null) { Clear(rawImage); return; }
        Apply(rawImage, value.Item, value.Components, color);
    }

    public static void Clear(RawImage rawImage)
    {
        if (rawImage == null) return;
        Transform child = rawImage.transform.Find(ChildName);
        MinecraftItemGraphic graphic = child == null ? null : child.GetComponent<MinecraftItemGraphic>();
        if (graphic != null)
        {
            graphic.SetEnchanted(false);
            graphic.enabled = false;
        }
        rawImage.enabled = false;
    }

    public static void PrepareForCanvas(RawImage rawImage, Canvas canvas)
    {
        if (canvas != null)
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 |
                                               AdditionalCanvasShaderChannels.TexCoord2 |
                                               AdditionalCanvasShaderChannels.TexCoord3;
        if (rawImage == null) return;
        Transform child = rawImage.transform.Find(ChildName);
        MinecraftItemGraphic graphic = child == null ? null : child.GetComponent<MinecraftItemGraphic>();
        if (graphic == null) return;
        graphic.SetVerticesDirty();
        graphic.SetMaterialDirty();
    }

    private static MinecraftItemGraphic GetOrCreate(RawImage rawImage)
    {
        Transform existing = rawImage.transform.Find(ChildName);
        if (existing != null) return existing.GetComponent<MinecraftItemGraphic>();

        var child = ClientGameUiElementFactory.Create(rawImage.transform, ChildName, typeof(CanvasRenderer));
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;

        MinecraftItemGraphic graphic = child.AddComponent<MinecraftItemGraphic>();
        graphic.raycastTarget = false;
        return graphic;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        Canvas canvas = canvasRenderer.GetComponentInParent<Canvas>();
        PrepareForCanvas(null, canvas);
        EnsureMaterial();
        SetMaterialDirty();
    }

    public void SetItem(Items value)
    {
        if (item == value) return;
        item = value;
        SetVerticesDirty();
    }

    private void SetEnchanted(bool enchanted)
    {
        if (glintOverlay) return;
        if (!enchanted)
        {
            if (glintGraphic != null) glintGraphic.gameObject.SetActive(false);
            return;
        }
        if (glintGraphic == null)
        {
            var child = ClientGameUiElementFactory.Create(transform, GlintChildName, typeof(CanvasRenderer));
            RectTransform rect = (RectTransform)child.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            glintGraphic = child.AddComponent<MinecraftItemGraphic>();
            glintGraphic.glintOverlay = true;
            glintGraphic.raycastTarget = false;
            glintGraphic.SetMaterialDirty();
        }
        glintGraphic.SetItem(item);
        glintGraphic.color = color;
        glintGraphic.gameObject.SetActive(true);
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        if (item == Items.Empty) return;
        if (!Cache.TryGetValue(item, out BakedModel model))
        {
            model = Bake(item);
            Cache[item] = model;
        }

        Rect rect = GetPixelAdjustedRect();
        float size = Mathf.Min(rect.width, rect.height);
        Vector2 center = rect.center;
        for (int index = 0; index < model.Vertices.Count; index++)
        {
            UIVertex vertex = model.Vertices[index];
            vertex.position = new Vector3(center.x + vertex.position.x * size,
                center.y + vertex.position.y * size, vertex.position.z);
            vertex.color = (Color32)((Color)vertex.color * color);
            helper.AddVert(vertex);
        }
        for (int index = 0; index < model.Indices.Count; index += 3)
            helper.AddTriangle(model.Indices[index], model.Indices[index + 1], model.Indices[index + 2]);
    }

    private static BakedModel Bake(Items value)
    {
        // Vanilla declares chest items as builtin/entity and supplies no JSON elements.
        // They therefore need the same small procedural representation that the world
        // block uses instead of going through the ordinary model metadata baker.
        if (value == Items.Chest) return BakeChest();
        if (BlockRegistry.Types.TryGetValue(value, out BlockType block) && block.Category == BlockCategory.Plant)
            return BakePlant(value, block);
        if (TryExplicitBlockIcon(value, out string explicitIcon)) return BakeCatalogIcon(explicitIcon);
        if (!MinecraftModelDatabase.TryGet(value, out MinecraftModelDatabase.Model source))
        {
            if (TryCatalogItemIcon(value, out string itemIcon))
            {
                Debug.LogWarning($"Missing baked Minecraft model for item {(int)value} ({value}); using catalog icon '{itemIcon}'");
                return BakeCatalogIcon(itemIcon);
            }
            if (block != null)
            {
                Debug.LogWarning($"Missing baked Minecraft model for block {(int)value} ({value}); using procedural catalog block model");
                return BakeCatalogBlock(block);
            }
            if (MinecraftModelDatabase.IsAvailable) Debug.LogError($"Missing baked Minecraft model and catalog fallback for item {(int)value} ({value})");
            return new BakedModel();
        }
        if (source.generated) return BakeGenerated(source);
        if ((source.elements == null || source.elements.Length == 0) && block != null)
        {
            Debug.LogWarning($"Empty baked Minecraft model for block {(int)value} ({value}); using procedural catalog block model");
            return BakeCatalogBlock(block);
        }
        return BakeElements(source, value);
    }

    private static bool TryExplicitBlockIcon(Items value, out string icon)
    {
        foreach (BlockContentDefinition definition in ContentCatalog.Document.blocks)
            if (definition.id == (int)value && !string.IsNullOrEmpty(definition.icon))
            {
                icon = definition.icon;
                return true;
            }
        icon = "";
        return false;
    }

    private static bool TryCatalogItemIcon(Items value, out string icon)
    {
        foreach (ItemContentDefinition definition in ContentCatalog.Document.items)
            if (definition.id == (int)value && !string.IsNullOrEmpty(definition.icon))
            {
                icon = definition.icon;
                return true;
            }
        icon = "";
        return false;
    }

    private static BakedModel BakeCatalogIcon(string icon)
    {
        var model = new BakedModel();
        Vector3[] corners =
        {
            new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f),
            new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f)
        };
        AddQuad(model, corners[0], corners[1], corners[2], corners[3],
            BlockTextureLibrary.Instance.ResolveItemTexture(icon), 0, -1, 0, 1f, true, null);
        return model;
    }

    private static BakedModel BakeCatalogBlock(BlockType block)
    {
        var model = new BakedModel();
        var display = new MinecraftModelDatabase.Display
        {
            rotation = new Vector3(30f, 45f, 0f),
            scale = Vector3.one * 0.625f
        };
        Vector3 from = Vector3.one * -0.5f;
        Vector3 to = Vector3.one * 0.5f;
        // The catalog uses VoxelData.FaceChecks order: north, south, up, down, west, east.
        string[] directions = { "north", "south", "up", "down", "west", "east" };
        for (int face = 0; face < directions.Length; face++)
        {
            Vector3[] points = FacePoints(directions[face], from, to);
            for (int corner = 0; corner < points.Length; corner++) points[corner] = ApplyDisplay(points[corner], display);
            Vector3 normal = Vector3.Cross(points[1] - points[0], points[2] - points[0]).normalized;
            if (normal.z >= -0.001f) continue;
            int texture = block.GetTextureId(block, 0, face);
            byte tint = block.FaceTints[0][face];
            int overlay = block.FaceOverlayTextures[0][face];
            byte overlayTint = block.FaceOverlayTints[0][face];
            AddQuad(model, points[0], points[1], points[2], points[3], texture, tint, overlay, overlayTint,
                DirectionLight(directions[face]), false, null);
        }
        return model;
    }

    private static BakedModel BakePlant(Items item, BlockType block)
    {
        var model = new BakedModel();
        Vector3[] corners =
        {
            new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f),
            new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f)
        };
        byte tint = item == Items.ShortGrass ? (byte)1 : (byte)0;
        AddQuad(model, corners[0], corners[1], corners[2], corners[3],
            block.FaceTextures[0][0], tint, -1, 0, 1f, false, null);
        return model;
    }

    private static BakedModel BakeChest()
    {
        var model = new BakedModel();
        var display = new MinecraftModelDatabase.Display
        {
            rotation = new Vector3(30f, 225f, 0f),
            scale = Vector3.one * 0.625f
        };
        Vector3 from = Vector3.one * -0.5f;
        Vector3 to = Vector3.one * 0.5f;
        string[] directions = { "north", "south", "west", "east", "up", "down" };
        string[] textures = { "chest_front", "chest_back", "chest_side", "chest_side", "chest_top", "chest_bottom" };

        for (int face = 0; face < directions.Length; face++)
        {
            Vector3[] points = FacePoints(directions[face], from, to);
            for (int corner = 0; corner < points.Length; corner++)
                points[corner] = ApplyDisplay(points[corner], display);
            Vector3 normal = Vector3.Cross(points[1] - points[0], points[2] - points[0]).normalized;
            if (normal.z >= -0.001f) continue;
            AddQuad(model, points[0], points[1], points[2], points[3],
                BlockTextureLibrary.Instance.ResolveTexture(textures[face]), 0, -1, 0,
                DirectionLight(directions[face]), false, null);
        }
        return model;
    }

    private static BakedModel BakeGenerated(MinecraftModelDatabase.Model source)
    {
        var model = new BakedModel();
        string texture = source.Texture("layer0");
        string itemKey = OptionalTextureKey(texture, "item/");
        string blockKey = OptionalTextureKey(texture, "block/");
        bool usesItemTexture = !string.IsNullOrEmpty(itemKey);
        if (!usesItemTexture && string.IsNullOrEmpty(blockKey))
        {
            Debug.LogError("Unsupported generated Minecraft texture: " + texture);
            return model;
        }
        int layer = usesItemTexture
            ? BlockTextureLibrary.Instance.ResolveItemTexture(itemKey)
            : BlockTextureLibrary.Instance.ResolveTexture(blockKey);
        Vector3[] corners =
        {
            new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f),
            new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f)
        };
        // Generated/handheld models already lie in the UI's XY plane. The -90 degree
        // Minecraft-to-Unity correction used for block geometry would turn this quad
        // edge-on and make swords, tools and food invisible.
        for (int index = 0; index < corners.Length; index++)
            corners[index] = ApplyGeneratedDisplay(corners[index], source.gui);
        AddQuad(model,
            corners[0], corners[1], corners[2], corners[3],
            layer, 0, -1, 0, 1f, usesItemTexture, null);
        return model;
    }

    private sealed class PendingFace
    {
        public Vector3[] Points;
        public MinecraftModelDatabase.Face Face;
        public float Depth;
        public float Light;
        public int Order;
    }

    private static BakedModel BakeElements(MinecraftModelDatabase.Model source, Items item)
    {
        var model = new BakedModel();
        var pending = new List<PendingFace>();
        int order = 0;
        if (source.elements == null) return model;
        foreach (MinecraftModelDatabase.Element element in source.elements)
        {
            if (element.faces == null) continue;
            foreach (MinecraftModelDatabase.Face face in element.faces)
            {
                Vector3[] points = FacePoints(face.direction, element.from / 16f - Vector3.one * 0.5f,
                    element.to / 16f - Vector3.one * 0.5f);
                for (int index = 0; index < points.Length; index++)
                {
                    points[index] = ApplyElementRotation(points[index], element.rotation);
                    points[index] = ApplyDisplay(points[index], source.gui);
                }
                Vector3 normal = Vector3.Cross(points[1] - points[0], points[2] - points[0]).normalized;
                if (normal.z >= -0.001f) continue;
                float light = element.shade ? DirectionLight(face.direction) : 1f;
                pending.Add(new PendingFace { Points = points, Face = face,
                    Depth = (points[0].z + points[1].z + points[2].z + points[3].z) * 0.25f,
                    Light = light, Order = order++ });
            }
        }
        pending.Sort((left, right) =>
        {
            int depth = right.Depth.CompareTo(left.Depth);
            return depth != 0 ? depth : left.Order.CompareTo(right.Order);
        });
        foreach (PendingFace entry in pending)
        {
            string key = TextureKey(entry.Face.texture, "block/");
            int layer = BlockTextureLibrary.Instance.ResolveTexture(key);
            byte tint = entry.Face.tintIndex >= 0 ? TintFor(item) : (byte)0;
            AddQuad(model, entry.Points[0], entry.Points[1], entry.Points[2], entry.Points[3],
                layer, tint, -1, 0, entry.Light, false, FaceUv(entry.Face));
        }
        return model;
    }

    private static Vector3[] FacePoints(string direction, Vector3 from, Vector3 to)
    {
        switch (direction)
        {
            case "north": return new[] { new Vector3(from.x, from.y, from.z), new Vector3(from.x, to.y, from.z), new Vector3(to.x, from.y, from.z), new Vector3(to.x, to.y, from.z) };
            case "south": return new[] { new Vector3(to.x, from.y, to.z), new Vector3(to.x, to.y, to.z), new Vector3(from.x, from.y, to.z), new Vector3(from.x, to.y, to.z) };
            case "west": return new[] { new Vector3(from.x, from.y, to.z), new Vector3(from.x, to.y, to.z), new Vector3(from.x, from.y, from.z), new Vector3(from.x, to.y, from.z) };
            case "east": return new[] { new Vector3(to.x, from.y, from.z), new Vector3(to.x, to.y, from.z), new Vector3(to.x, from.y, to.z), new Vector3(to.x, to.y, to.z) };
            case "up": return new[] { new Vector3(from.x, to.y, from.z), new Vector3(from.x, to.y, to.z), new Vector3(to.x, to.y, from.z), new Vector3(to.x, to.y, to.z) };
            default: return new[] { new Vector3(from.x, from.y, to.z), new Vector3(from.x, from.y, from.z), new Vector3(to.x, from.y, to.z), new Vector3(to.x, from.y, from.z) };
        }
    }

    private static Vector3 ApplyElementRotation(Vector3 point, MinecraftModelDatabase.ElementRotation rotation)
    {
        if (rotation == null || Mathf.Approximately(rotation.angle, 0f)) return point;
        Vector3 origin = rotation.origin / 16f - Vector3.one * 0.5f;
        Vector3 axis = rotation.axis == "x" ? Vector3.right : rotation.axis == "z" ? Vector3.forward : Vector3.up;
        Vector3 transformed = Quaternion.AngleAxis(rotation.angle, axis) * (point - origin);
        if (rotation.rescale)
        {
            float scale = 1f / Mathf.Cos(Mathf.Abs(rotation.angle) * Mathf.Deg2Rad);
            if (axis != Vector3.right) transformed.x *= scale;
            if (axis != Vector3.up) transformed.y *= scale;
            if (axis != Vector3.forward) transformed.z *= scale;
        }
        return transformed + origin;
    }

    private static Vector3 ApplyDisplay(Vector3 point, MinecraftModelDatabase.Display display)
    {
        if (display == null) return point;
        point = Vector3.Scale(point, display.scale);
        // Minecraft's block item yaw is mirrored relative to our UI camera.
        // +90 keeps the model's north/front face visible on the right.
        Quaternion y = Quaternion.AngleAxis(display.rotation.y + 90f, Vector3.up);
        Quaternion x = Quaternion.AngleAxis(-display.rotation.x, Vector3.right);
        Quaternion z = Quaternion.AngleAxis(-display.rotation.z, Vector3.forward);
        point = x * y * z * point;
        point += display.translation / 16f;
        return point;
    }

    private static Vector3 ApplyGeneratedDisplay(Vector3 point, MinecraftModelDatabase.Display display)
    {
        if (display == null) return point;
        point = Vector3.Scale(point, display.scale);
        Quaternion y = Quaternion.AngleAxis(display.rotation.y, Vector3.up);
        Quaternion x = Quaternion.AngleAxis(-display.rotation.x, Vector3.right);
        Quaternion z = Quaternion.AngleAxis(-display.rotation.z, Vector3.forward);
        point = x * y * z * point;
        point += display.translation / 16f;
        return point;
    }

    private static Vector2[] FaceUv(MinecraftModelDatabase.Face face)
    {
        Vector4 value = face.uv / 16f;
        Vector2[] uv = { new Vector2(value.x, 1f - value.w), new Vector2(value.x, 1f - value.y),
            new Vector2(value.z, 1f - value.w), new Vector2(value.z, 1f - value.y) };
        int turns = ((face.rotation / 90) % 4 + 4) % 4;
        while (turns-- > 0) uv = new[] { uv[2], uv[0], uv[3], uv[1] };
        return uv;
    }

    private static float DirectionLight(string direction) => direction == "up" ? 1f : direction == "down" ? 0.5f :
        (direction == "north" || direction == "south" ? 0.8f : 0.6f);

    private static byte TintFor(Items item) => item.ToString().IndexOf("leaves", System.StringComparison.OrdinalIgnoreCase) >= 0 ? (byte)3 : (byte)1;

    private static string TextureKey(string resource, string type)
    {
        string prefix = "minecraft:" + type;
        if (string.IsNullOrEmpty(resource) || !resource.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogError("Unsupported baked Minecraft texture: " + resource);
            return "";
        }
        return resource.Substring(prefix.Length);
    }

    private static string OptionalTextureKey(string resource, string type)
    {
        string prefix = "minecraft:" + type;
        return !string.IsNullOrEmpty(resource) && resource.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)
            ? resource.Substring(prefix.Length)
            : "";
    }

    private static void AddQuad(BakedModel model, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
        int layer, byte tint, int overlay, byte overlayTint, float light, bool itemTexture, Vector2[] customUv)
    {
        int start = model.Vertices.Count;
        Vector3[] positions = { p0, p1, p2, p3 };
        Vector2[] uv = customUv ?? new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1) };
        for (int corner = 0; corner < 4; corner++)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.position = positions[corner];
            vertex.uv0 = uv[corner];
            vertex.uv1 = new Vector2(layer, tint);
            vertex.uv2 = new Vector2(overlay + 1, overlayTint);
            vertex.uv3 = new Vector2(itemTexture ? 1f : 0f, 0f);
            vertex.color = new Color(light, light, light, 1f);
            model.Vertices.Add(vertex);
        }
        model.Indices.Add(start); model.Indices.Add(start + 1); model.Indices.Add(start + 2);
        model.Indices.Add(start + 2); model.Indices.Add(start + 1); model.Indices.Add(start + 3);
    }

    private static void EnsureMaterial()
    {
        if (sharedMaterial == null)
        {
            // Keep a serialized Resources material: Shader.Find alone works in the
            // Editor but does not keep this runtime-only UI shader in a WebGL build.
            Material template = GameContent.Load<Material>("Materials/Minecraft Item UI");
            if (template == null)
            {
                Debug.LogError("Resources/Materials/Minecraft Item UI material is missing.");
                return;
            }
            sharedMaterial = new Material(template) { name = "Minecraft Item UI (Runtime)" };
        }
        if (sharedGlintMaterial == null)
        {
            Material template = GameContent.Load<Material>("Materials/Enchantment Glint UI");
            if (template != null) sharedGlintMaterial = new Material(template) { name = "Enchantment Glint UI (Runtime)" };
        }
        if (BlockTextureLibrary.Instance != null)
        {
            sharedMaterial.SetTexture("_BlockTex", BlockTextureLibrary.Instance.TextureArray);
            sharedMaterial.SetTexture("_ItemTex", BlockTextureLibrary.Instance.ItemTextureArray);
            if (sharedGlintMaterial != null)
            {
                sharedGlintMaterial.SetTexture("_BlockTex", BlockTextureLibrary.Instance.TextureArray);
                sharedGlintMaterial.SetTexture("_ItemTex", BlockTextureLibrary.Instance.ItemTextureArray);
            }
        }
    }

    public override Material material
    {
        get
        {
            EnsureMaterial();
            return glintOverlay ? sharedGlintMaterial : sharedMaterial;
        }
        set { }
    }
}

#endif
