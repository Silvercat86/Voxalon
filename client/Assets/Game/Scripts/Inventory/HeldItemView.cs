using UnityEngine;

public sealed class HeldItemView : MonoBehaviour
{
    private const float MiningStrokeDuration = .32f;
    [SerializeField] private GameObject armGroup;
    [SerializeField] private GameObject blockObject;
    [SerializeField] private GameObject itemObject;
    [SerializeField] private AudioSource pickupAudio;
    private Inventory inventory;
    private Player player;
    private Vector3 restingArmPosition;
    private Quaternion restingArmRotation;
    private bool wasBreaking;
    private int lastSwingVersion;
    private float attackDuration = .32f;
    private float miningStartedAt;
    private float attackStartedAt = -10f;

    public void Initialize(Inventory source, Player owner = null)
    {
        if (inventory != null) inventory.SelectedItemChanged -= Render;
        if (inventory != null) inventory.ItemAdded -= PlayPickup;
        inventory = source;
        player = owner;
        lastSwingVersion = owner != null ? owner.SwingVersion : 0;
        if (pickupAudio == null) pickupAudio = gameObject.AddComponent<AudioSource>();
        pickupAudio.Stop();
        pickupAudio.clip = null;
        pickupAudio.playOnAwake = false;
        pickupAudio.loop = false;
        pickupAudio.spatialBlend = 0f;
        if (armGroup != null)
        {
            restingArmPosition = armGroup.transform.localPosition;
            restingArmRotation = armGroup.transform.localRotation;
        }
        if (inventory == null) return;
        inventory.SelectedItemChanged += Render;
        inventory.ItemAdded += PlayPickup;
        Render(inventory.GetSelectedInventoryBlock());
    }

    public void PlayPickup() => MinecraftSoundEffects.PlayPickup(pickupAudio);

    private void LateUpdate()
    {
        if (armGroup == null || player == null) return;
        float now = Time.unscaledTime;
        bool breaking = player.IsBreaking;
        if (breaking && !wasBreaking) miningStartedAt = now;
        if (player.SwingVersion != lastSwingVersion)
        {
            lastSwingVersion = player.SwingVersion;
            attackStartedAt = now;
            attackDuration = player.SwingDuration;
        }
        wasBreaking = breaking;

        float miningStroke = breaking ? PlayerArmSwing.Stroke(now - miningStartedAt, MiningStrokeDuration, true) : 0f;
        float attackStroke = PlayerArmSwing.Stroke(now - attackStartedAt, attackDuration);
        float stroke = Mathf.Max(miningStroke, attackStroke);
        Vector3 grip = FirstPersonHeldItemSwing.Grip(itemObject, blockObject);
        FirstPersonHeldItemSwing.Pose(restingArmPosition, restingArmRotation, grip, stroke,
            out Vector3 position, out Quaternion rotation);
        armGroup.transform.localPosition = position;
        armGroup.transform.localRotation = rotation;
    }

    private void Render(InventoryItem selected)
    {
        if (armGroup != null)
            foreach (Transform child in armGroup.transform) child.gameObject.SetActive(false);
        if (Inventory.IsEmptyBlock(selected)) return;

        bool renderAsItem = BlockRegistry.Types.TryGetValue(selected.Item, out BlockType selectedBlock) &&
            (selectedBlock.Category == BlockCategory.Door || selectedBlock.Category == BlockCategory.Plant);
        if (BlockRegistry.Types.ContainsKey(selected.Item) && !renderAsItem && blockObject != null)
        {
            BlockObject display = blockObject.GetComponent<BlockObject>();
            if (display == null) return;
            display.Block = selected.Item;
            BlockDisplayMeshBuilder.Build(blockObject, selected.Item);
            EnchantmentGlintView.Apply(blockObject.GetComponent<MeshRenderer>(), ItemEnchantmentGlint.HasGlint(selected));
            blockObject.SetActive(true);
            return;
        }

        if (!ItemRegistry.Types.ContainsKey(selected.Item) && !renderAsItem || itemObject == null) return;
        SpriteToVoxel voxel = itemObject.GetComponent<SpriteToVoxel>();
        if (voxel == null) return;
        voxel.sourceTexture = ItemIconResolver.Resolve(selected.Item);
        voxel.GenerateVoxelSprite();
        ItemHandRendering.Apply(itemObject);
        EnchantmentGlintView.Apply(itemObject.GetComponent<MeshRenderer>(), ItemEnchantmentGlint.HasGlint(selected));
        itemObject.SetActive(true);
    }

    private void OnDestroy()
    {
        if (armGroup != null)
        {
            armGroup.transform.localPosition = restingArmPosition;
            armGroup.transform.localRotation = restingArmRotation;
        }
        if (inventory != null) inventory.SelectedItemChanged -= Render;
        if (inventory != null) inventory.ItemAdded -= PlayPickup;
    }
}

public static class FirstPersonHeldItemSwing
{
    private static readonly Vector3 BlockGrip = new Vector3(0f, -.5f, -.5f);

    public static Vector3 Grip(GameObject item, GameObject block)
    {
        // Both displays share the block's scene pose and therefore the same swing pivot.
        if (block != null)
            return block.transform.localPosition + block.transform.localRotation *
                Vector3.Scale(BlockGrip, block.transform.localScale);
        return item != null ? item.transform.localPosition : Vector3.zero;
    }

    public static void Pose(Vector3 restPosition, Quaternion restRotation, Vector3 grip, float stroke,
        out Vector3 position, out Quaternion rotation)
    {
        // The scene's held-item rotation points the pickaxe head up and back.
        // Positive camera-space X pitches that head forward into the target.
        Quaternion swing = Quaternion.Euler(55f * stroke, -18f * stroke, 16f * stroke);
        Vector3 reach = new Vector3(-.09f, .025f, .04f) * stroke;
        position = restPosition + restRotation * (grip - swing * grip + reach);
        rotation = restRotation * swing;
    }
}

public static class ItemIconResolver
{
    public static Texture Resolve(Items item)
    {
        if (BlockRegistry.Types.TryGetValue(item, out BlockType block)) return block.GetIcon();
        return ItemRegistry.Types.TryGetValue(item, out ItemType definition) ? definition.Icon() : null;
    }
}

/// <summary>Geometry-matched glint overlay for held items, blocks, and worn armor.</summary>
public static class EnchantmentGlintView
{
    private const string OverlayName = "__EnchantmentGlint";
    private static Material template;
    private static readonly int MaskTex = Shader.PropertyToID("_MaskTex");
    private static readonly int UseMask = Shader.PropertyToID("_UseMask");

    public static void Apply(MeshRenderer source, bool enchanted, Texture alphaMask = null)
    {
        if (source == null) return;
        Transform child = source.transform.Find(OverlayName);
        if (!enchanted)
        {
            if (child != null) child.gameObject.SetActive(false);
            return;
        }

        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        if (sourceFilter == null || sourceFilter.sharedMesh == null) return;
        if (template == null) template = GameContent.Load<Material>("Materials/Enchantment Glint 3D");
        if (template == null)
        {
            Debug.LogError("Resources/Materials/Enchantment Glint 3D material is missing.");
            return;
        }

        if (child == null)
        {
            var overlay = new GameObject(OverlayName, typeof(MeshFilter), typeof(MeshRenderer));
            child = overlay.transform;
            child.SetParent(source.transform, false);
            child.localPosition = Vector3.zero;
            child.localRotation = Quaternion.identity;
            child.localScale = Vector3.one;
        }
        child.GetComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
        MeshRenderer renderer = child.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = template;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture(MaskTex, alphaMask != null ? alphaMask : Texture2D.whiteTexture);
        properties.SetFloat(UseMask, alphaMask != null ? 1f : 0f);
        renderer.SetPropertyBlock(properties);
        child.gameObject.SetActive(true);
    }
}
