using System.Collections.Generic;
using System.Collections;
using UnityEngine;

public sealed class RemotePlayerView : MonoBehaviour
{
    private const float InterpolationDelay = 0.1f;
    private const float MaxSnapshotAge = 1f;

    private readonly List<TimedState> snapshots = new List<TimedState>(32);
    private readonly List<Renderer> bodyRenderers = new List<Renderer>();
    private readonly List<Renderer>[] armorRenderers =
    {
        new List<Renderer>(), new List<Renderer>(), new List<Renderer>(), new List<Renderer>()
    };
    private int damageFlashVersion;
    private readonly Dictionary<string, Material> armorMaterials = new Dictionary<string, Material>();
    private Transform heldItemRoot;
    private SpriteToVoxel heldItemVoxel;
    private GameObject heldBlockObject;
    private Material heldBlockMaterial;

    private Transform bodyRoot;
    private Transform headPivot;
    private Transform leftArmPivot;
    private Transform rightArmPivot;
    private Transform leftLegPivot;
    private Transform rightLegPivot;

    private float bodyYaw;
    private float walkPhase;
    private byte previousPoseFlags;
    private float attackSwingStartedAt = -10f;
    private float miningSwingStartedAt;
    private bool initialized;

    public uint EntityId { get; private set; }
    public double LastPacketTime { get; private set; }
    public Vector3 LatestPosition { get; private set; }

    public void Initialize(uint entityId, Material material, Material overlayMaterial, bool legacySkin,
        Material blockMaterial = null)
    {
        if (initialized)
            return;

        initialized = true;
        heldBlockMaterial = blockMaterial;
        EntityId = entityId;
        name = $"RemotePlayer_{entityId}";

        bodyRoot = CreatePivot("BodyRoot", transform, Vector3.zero);
        CreatePart("Body", MinecraftSkinMesh.Part.Body, bodyRoot, new Vector3(0f, 1.075f, 0f), new Vector3(0.5f, 0.65f, 0.25f), material, overlayMaterial, legacySkin);

        headPivot = CreatePivot("HeadPivot", transform, new Vector3(0f, 1.4f, 0f));
        CreatePart("Head", MinecraftSkinMesh.Part.Head, headPivot, new Vector3(0f, 0.225f, 0f), new Vector3(0.5f, 0.45f, 0.5f), material, overlayMaterial, legacySkin);

        leftArmPivot = CreatePivot("LeftArmPivot", bodyRoot, new Vector3(-0.375f, 1.4f, 0f));
        rightArmPivot = CreatePivot("RightArmPivot", bodyRoot, new Vector3(0.375f, 1.4f, 0f));
        leftLegPivot = CreatePivot("LeftLegPivot", bodyRoot, new Vector3(-0.14f, 0.75f, 0f));
        rightLegPivot = CreatePivot("RightLegPivot", bodyRoot, new Vector3(0.14f, 0.75f, 0f));

        CreatePart("LeftArm", MinecraftSkinMesh.Part.LeftArm, leftArmPivot, new Vector3(0f, -0.325f, 0f), new Vector3(0.24f, 0.65f, 0.25f), material, overlayMaterial, legacySkin);
        CreatePart("RightArm", MinecraftSkinMesh.Part.RightArm, rightArmPivot, new Vector3(0f, -0.325f, 0f), new Vector3(0.24f, 0.65f, 0.25f), material, overlayMaterial, legacySkin);
        CreatePart("LeftLeg", MinecraftSkinMesh.Part.LeftLeg, leftLegPivot, new Vector3(0f, -0.375f, 0f), new Vector3(0.26f, 0.75f, 0.25f), material, overlayMaterial, legacySkin);
        CreatePart("RightLeg", MinecraftSkinMesh.Part.RightLeg, rightLegPivot, new Vector3(0f, -0.375f, 0f), new Vector3(0.26f, 0.75f, 0.25f), material, overlayMaterial, legacySkin);
        CreateArmorVisuals();
    }

    public void SetEquipment(ushort[] itemIds, ushort heldItemId = 0, byte glintFlags = 0)
    {
        for (int slot = 0; slot < armorRenderers.Length; slot++)
        {
            ushort itemId = itemIds != null && slot < itemIds.Length ? itemIds[slot] : (ushort)0;
            Material armorMaterial = ResolveArmorMaterial(itemId, slot == 2);
            foreach (Renderer renderer in armorRenderers[slot])
            {
                renderer.sharedMaterial = armorMaterial;
                renderer.gameObject.SetActive(itemId != 0 && armorMaterial != null);
                EnchantmentGlintView.Apply(renderer as MeshRenderer,
                    itemId != 0 && armorMaterial != null && (glintFlags & (1 << slot)) != 0,
                    armorMaterial != null ? armorMaterial.mainTexture : null);
            }
        }
        SetHeldItem(heldItemId, (glintFlags & 0x10) != 0);
    }

    private void CreateArmorVisuals()
    {
        CreateArmorPart(0, "Helmet", MinecraftSkinMesh.Part.Head, headPivot,
            new Vector3(0f, .225f, 0f), new Vector3(.55f, .50f, .55f));
        CreateArmorPart(1, "Chestplate", MinecraftSkinMesh.Part.Body, bodyRoot,
            new Vector3(0f, 1.075f, 0f), new Vector3(.55f, .70f, .30f));
        CreateArmorPart(1, "LeftPauldron", MinecraftSkinMesh.Part.LeftArm, leftArmPivot,
            new Vector3(0f, -.325f, 0f), new Vector3(.29f, .69f, .30f));
        CreateArmorPart(1, "RightPauldron", MinecraftSkinMesh.Part.RightArm, rightArmPivot,
            new Vector3(0f, -.325f, 0f), new Vector3(.29f, .69f, .30f));
        CreateArmorPart(2, "LeggingsWaist", MinecraftSkinMesh.Part.Body, bodyRoot,
            new Vector3(0f, 1.075f, 0f), new Vector3(.53f, .68f, .28f));
        CreateArmorPart(2, "LeftLeggings", MinecraftSkinMesh.Part.LeftLeg, leftLegPivot,
            new Vector3(0f, -.375f, 0f), new Vector3(.29f, .78f, .29f));
        CreateArmorPart(2, "RightLeggings", MinecraftSkinMesh.Part.RightLeg, rightLegPivot,
            new Vector3(0f, -.375f, 0f), new Vector3(.29f, .78f, .29f));
        CreateArmorPart(3, "LeftBoot", MinecraftSkinMesh.Part.LeftLeg, leftLegPivot,
            new Vector3(0f, -.375f, 0f), new Vector3(.30f, .79f, .30f));
        CreateArmorPart(3, "RightBoot", MinecraftSkinMesh.Part.RightLeg, rightLegPivot,
            new Vector3(0f, -.375f, 0f), new Vector3(.30f, .79f, .30f));
        heldItemRoot = new GameObject("HeldItem").transform;
        heldItemRoot.SetParent(rightArmPivot, false);
        RemoteHeldItemPose.Apply(heldItemRoot, 0);
        var itemObject = new GameObject("VoxelItem");
        itemObject.transform.SetParent(heldItemRoot, false);
        // SpriteToVoxel builds the icon in XZ. Turn its top (+Z) toward +Y.
        itemObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        heldItemVoxel = itemObject.AddComponent<SpriteToVoxel>();
        heldItemVoxel.targetResolution = 16;
        heldItemVoxel.voxelSize = 1f / 16f;
        heldItemVoxel.targetLayerName = "Default";
        itemObject.SetActive(false);

        heldBlockObject = new GameObject("BlockItem");
        heldBlockObject.transform.SetParent(heldItemRoot, false);
        heldBlockObject.AddComponent<MeshFilter>();
        heldBlockObject.AddComponent<MeshRenderer>().sharedMaterial = heldBlockMaterial;
        heldBlockObject.SetActive(false);
        SetEquipment(null);
    }

    private static Material CreateArmorMaterial(string textureName)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent Cutout");
        var material = new Material(shader);
        Texture texture = GameContent.Load<Texture>("Content/Textures/Armor/" + textureName);
        material.mainTexture = texture;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_AlphaClip")) material.SetFloat("_AlphaClip", 1f);
        if (material.HasProperty("_Cutoff")) material.SetFloat("_Cutoff", .1f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.renderQueue = 2450;
        return material;
    }

    private Material ResolveArmorMaterial(ushort itemId, bool layer2)
    {
        if (itemId == 0 || !ItemRegistry.Types.TryGetValue((Items)itemId, out ItemType itemType) ||
            !itemType.Attributes.TryGetValue(AttributeKeys.ArmorMaterial, out object value) ||
            value is not string materialName || string.IsNullOrWhiteSpace(materialName)) return null;
        string textureName = materialName + "_layer_" + (layer2 ? 2 : 1);
        if (!armorMaterials.TryGetValue(textureName, out Material material))
        {
            material = CreateArmorMaterial(textureName);
            armorMaterials[textureName] = material;
        }
        return material;
    }

    private void CreateArmorPart(int slot, string partName, MinecraftSkinMesh.Part meshPart,
        Transform parent, Vector3 localPosition, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        part.GetComponent<MeshFilter>().sharedMesh = MinecraftSkinMesh.Create(meshPart, false, true);
        Collider collider = part.GetComponent<Collider>();
        if (collider != null) DisposeObject(collider);
        MeshRenderer renderer = part.GetComponent<MeshRenderer>();
        armorRenderers[slot].Add(renderer);
        bodyRenderers.Add(renderer);
    }

    private void SetHeldItem(ushort itemId, bool enchanted)
    {
        if (heldItemRoot == null) return;
        heldItemVoxel.gameObject.SetActive(false);
        heldBlockObject.SetActive(false);
        RemoteHeldItemPose.Apply(heldItemRoot, itemId);
        if (itemId == 0) return;

        Items item = (Items)itemId;
        bool renderAsItem = BlockRegistry.Types.TryGetValue(item, out BlockType blockType) &&
            blockType.Category == BlockCategory.Door;
        if (BlockRegistry.Types.ContainsKey(item) && !renderAsItem && heldBlockMaterial != null &&
            BlockDisplayMeshBuilder.Build(heldBlockObject, item))
        {
            EnchantmentGlintView.Apply(heldBlockObject.GetComponent<MeshRenderer>(), enchanted);
            heldBlockObject.SetActive(true);
            return;
        }

        Texture texture = ItemIconResolver.Resolve(item);
        if (texture == null) return;
        heldItemVoxel.sourceTexture = texture;
        heldItemVoxel.GenerateVoxelSprite();
        ItemHandRendering.Apply(heldItemVoxel.gameObject);
        EnchantmentGlintView.Apply(heldItemVoxel.GetComponent<MeshRenderer>(), enchanted);
        heldItemVoxel.gameObject.SetActive(true);
    }

    private void OnDestroy()
    {
        foreach (Material material in armorMaterials.Values) if (material != null) DisposeObject(material);
        armorMaterials.Clear();
        if (heldItemVoxel != null && heldItemVoxel.TryGetComponent(out MeshFilter itemFilter) &&
            itemFilter.sharedMesh != null) DisposeObject(itemFilter.sharedMesh);
        if (heldBlockObject != null && heldBlockObject.TryGetComponent(out MeshFilter blockFilter) &&
            blockFilter.sharedMesh != null) DisposeObject(blockFilter.sharedMesh);
    }

    private static void DisposeObject(Object value)
    {
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }

    public void PushState(EntityStateEvent state)
    {
        LastPacketTime = Time.realtimeSinceStartupAsDouble;
        LatestPosition = state.Position.ToVector3();
        snapshots.Add(new TimedState(state, LastPacketTime));

        if (snapshots.Count == 1)
        {
            transform.position = state.Position.ToVector3();
            bodyYaw = state.Yaw;
        }

        while (snapshots.Count > 32)
            snapshots.RemoveAt(0);
    }

    /// <summary>Respawns are discontinuities, so no pre-death snapshots may interpolate over them.</summary>
    public void ApplyRespawn(Vector3 position)
    {
        LatestPosition = position;
        snapshots.Clear();
        previousPoseFlags = 0;
        attackSwingStartedAt = -10f;
        transform.position = position;
        LastPacketTime = Time.realtimeSinceStartupAsDouble;
    }

    private void Update()
    {
        using (ClientPerformanceDiagnostics.RemotePlayerUpdate.Auto())
        {
        ClientPerformanceDiagnostics.RecordRemoteViewUpdate();
        if (snapshots.Count == 0)
            return;

        double renderTime = Time.realtimeSinceStartupAsDouble - InterpolationDelay;
        while (snapshots.Count >= 2 && snapshots[1].ReceivedAt <= renderTime)
            snapshots.RemoveAt(0);

        EntityStateEvent state;
        if (snapshots.Count >= 2)
        {
            TimedState from = snapshots[0];
            TimedState to = snapshots[1];
            float duration = Mathf.Max((float)(to.ReceivedAt - from.ReceivedAt), 0.001f);
            float t = Mathf.Clamp01((float)(renderTime - from.ReceivedAt) / duration);
            state = Interpolate(from.State, to.State, t);
        }
        else
        {
            state = snapshots[0].State;
        }

        Vector3 statePosition = state.Position.ToVector3();
        if ((transform.position - statePosition).sqrMagnitude > 100f)
            transform.position = statePosition;
        else
            transform.position = Vector3.Lerp(transform.position, statePosition, 20f * Time.deltaTime);

        using (ClientPerformanceDiagnostics.RemotePlayerAnimation.Auto())
            AnimateBody(state);

        double oldestAllowed = Time.realtimeSinceStartupAsDouble - MaxSnapshotAge;
        while (snapshots.Count > 1 && snapshots[0].ReceivedAt < oldestAllowed)
            snapshots.RemoveAt(0);
        }
    }

    private void AnimateBody(EntityStateEvent state)
    {
        float horizontalSpeed = new Vector2(state.Velocity.X, state.Velocity.Z).magnitude;
        float headBodyDelta = Mathf.DeltaAngle(bodyYaw, state.Yaw);

        if (Mathf.Abs(headBodyDelta) > 65f)
            bodyYaw += headBodyDelta - Mathf.Sign(headBodyDelta) * 65f;

        if (horizontalSpeed > 0.15f)
            bodyYaw = Mathf.MoveTowardsAngle(bodyYaw, state.Yaw, 220f * Time.deltaTime);

        bodyRoot.rotation = Quaternion.Euler(0f, bodyYaw, 0f);
        headPivot.rotation = Quaternion.Euler(NormalizePitch(state.Pitch), state.Yaw, 0f);

        float speed01 = Mathf.Clamp01(horizontalSpeed / 6f);
        bool sprinting = (state.Flags & PlayerPoseFlags.Sprinting) != 0;
        walkPhase += horizontalSpeed * (sprinting ? 6f : 4.5f) * Time.deltaTime;
        float swing = Mathf.Sin(walkPhase) * Mathf.Lerp(0f, sprinting ? 45f : 32f, speed01);

        leftArmPivot.localRotation = Quaternion.Euler(swing, 0f, 0f);
        float now = Time.unscaledTime;
        bool breaking = (state.Flags & PlayerPoseFlags.Breaking) != 0;
        bool swinging = (state.Flags & PlayerPoseFlags.Swinging) != 0;
        if (breaking && (previousPoseFlags & PlayerPoseFlags.Breaking) == 0)
            miningSwingStartedAt = now;
        if (swinging && (previousPoseFlags & PlayerPoseFlags.Swinging) == 0)
            attackSwingStartedAt = now;
        previousPoseFlags = state.Flags;
        float miningStroke = breaking ? PlayerArmSwing.Stroke(now - miningSwingStartedAt, .48f, true) : 0f;
        float attackStroke = PlayerArmSwing.Stroke(now - attackSwingStartedAt, .32f);
        float actionStroke = Mathf.Max(miningStroke, attackStroke);
        rightArmPivot.localRotation = Quaternion.Euler(-swing - actionStroke * 65f, 0f,
            -actionStroke * 8f);
        leftLegPivot.localRotation = Quaternion.Euler(-swing, 0f, 0f);
        rightLegPivot.localRotation = Quaternion.Euler(swing, 0f, 0f);
    }

    private static EntityStateEvent Interpolate(EntityStateEvent from, EntityStateEvent to, float t)
    {
        return new EntityStateEvent(
            to.EntityId,
            to.ClientTick,
            Lerp(from.Position, to.Position, t),
            Lerp(from.Velocity, to.Velocity, t),
            Mathf.LerpAngle(from.Yaw, to.Yaw, t),
            Mathf.LerpAngle(from.Pitch, to.Pitch, t),
            to.Flags);
    }

    private static Float3 Lerp(Float3 from, Float3 to, float t) => new Float3(
        Mathf.LerpUnclamped(from.X, to.X, t),
        Mathf.LerpUnclamped(from.Y, to.Y, t),
        Mathf.LerpUnclamped(from.Z, to.Z, t));

    private static float NormalizePitch(float pitch)
    {
        return pitch > 180f ? pitch - 360f : pitch;
    }

    private static Transform CreatePivot(string pivotName, Transform parent, Vector3 localPosition)
    {
        var pivot = new GameObject(pivotName).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = localPosition;
        return pivot;
    }

    private void CreatePart(string partName, MinecraftSkinMesh.Part skinPart, Transform parent, Vector3 localPosition, Vector3 scale, Material material, Material overlayMaterial, bool legacySkin)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        part.GetComponent<MeshFilter>().sharedMesh = MinecraftSkinMesh.Create(skinPart, false, legacySkin);

        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
            DisposeObject(collider);

        MeshRenderer renderer = part.GetComponent<MeshRenderer>();
        bodyRenderers.Add(renderer);
        if (material != null) renderer.sharedMaterial = material;

        if (overlayMaterial != null && (!legacySkin || skinPart == MinecraftSkinMesh.Part.Head))
        {
            GameObject overlay = new GameObject(partName + "Overlay");
            overlay.transform.SetParent(part.transform, false);
            overlay.transform.localScale = Vector3.one * 1.06f;
            overlay.AddComponent<MeshFilter>().sharedMesh = MinecraftSkinMesh.Create(skinPart, true, legacySkin);
            MeshRenderer overlayRenderer = overlay.AddComponent<MeshRenderer>();
            overlayRenderer.sharedMaterial = overlayMaterial;
            bodyRenderers.Add(overlayRenderer);
        }
    }

    public void ShowDamageFlash()
    {
        damageFlashVersion++;
        StartCoroutine(DamageFlash(damageFlashVersion));
    }

    private IEnumerator DamageFlash(int version)
    {
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_Color", Color.red);
        properties.SetColor("_BaseColor", Color.red);
        foreach (Renderer renderer in bodyRenderers) if (renderer != null) renderer.SetPropertyBlock(properties);
        yield return new WaitForSeconds(.16f);
        if (version != damageFlashVersion) yield break;
        foreach (Renderer renderer in bodyRenderers) if (renderer != null) renderer.SetPropertyBlock(null);
    }

    private readonly struct TimedState
    {
        public readonly EntityStateEvent State;
        public readonly double ReceivedAt;

        public TimedState(EntityStateEvent state, double receivedAt)
        {
            State = state;
            ReceivedAt = receivedAt;
        }
    }
}

public static class PlayerArmSwing
{
    // One forward stroke; the mining loop repeats it while the break flag is held.
    public static float Stroke(float elapsed, float duration, bool repeat = false)
    {
        if (elapsed < 0f || duration <= 0f || (!repeat && elapsed >= duration)) return 0f;
        return Mathf.Sin(Mathf.PI * Mathf.Repeat(elapsed, duration) / duration);
    }
}

/// <summary>Converts Minecraft's right-hand display pose into the animated arm's local space.</summary>
public static class RemoteHeldItemPose
{
    // RightArmPivot is at shoulder height. Keep the grip on the palm even when
    // the model display rotation changes the direction of the tool.
    private static readonly Vector3 Palm = new Vector3(0f, -.54f, -.02f);
    private const float HandheldPitchCorrection = -8f;
    private const float HandheldScale = .88f;
    private const float HeldBlockScale = .5f;
    private static readonly Vector3 HandleEnd = new Vector3(-.375f, -.375f, 0f);
    private static readonly Vector3 ItemModelOrigin = new Vector3(0f, -.39f, .015f);
    private static readonly Vector3 BlockModelOrigin = new Vector3(0f, -.70f, .20f);
    private static readonly MinecraftModelDatabase.Display FallbackDisplay = new MinecraftModelDatabase.Display
    {
        translation = new Vector3(0f, 3f, 1f),
        scale = Vector3.one * .55f
    };

    public static void Apply(Transform itemRoot, ushort itemId)
    {
        if (itemRoot == null) return;
        MinecraftModelDatabase.Model model = null;
        if (itemId != 0)
            MinecraftModelDatabase.TryGet((Items)itemId, out model);
        bool block = itemId != 0 && BlockRegistry.Types.TryGetValue((Items)itemId, out BlockType blockType) &&
            blockType.Category != BlockCategory.Door;
        MinecraftModelDatabase.Display display = model?.thirdPersonRight ?? FallbackDisplay;
        // Minecraft model translations are in sixteenths of a block. The
        // held-item layer also turns the hand frame before applying this pose.
        // Its +90 X in Unity points the tool forward (+Z) from the palm.
        Quaternion x = Quaternion.AngleAxis(-display.rotation.x, Vector3.right);
        Quaternion y = Quaternion.AngleAxis(display.rotation.y, Vector3.up);
        // The item texture has its handle at bottom-left. Unlike the canvas GUI
        // conversion, the upright hand mesh needs positive model Z rotation.
        Quaternion z = Quaternion.AngleAxis(display.rotation.z, Vector3.forward);
        bool handheld = model?.resolvedParent == "item/handheld";
        Quaternion handFrame = Quaternion.AngleAxis(90f, Vector3.right) *
            Quaternion.AngleAxis(180f, Vector3.up);
        Quaternion gripPitch = handheld
            ? Quaternion.AngleAxis(HandheldPitchCorrection, Vector3.right)
            : Quaternion.identity;
        Quaternion pose = gripPitch * (handheld ? handFrame : Quaternion.identity) * x * y * z;
        if (block)
        {
            // VoxelVerts 0 and 6 are opposite cube corners (a body diagonal).
            // Aim that corner-to-corner line outward from the right arm, whose
            // long axis is local -Y. The near corner then sits inside the hand.
            Vector3 bodyDiagonal = (VoxelData.VoxelVerts[6] - VoxelData.VoxelVerts[0]).normalized;
            pose = Quaternion.FromToRotation(pose * bodyDiagonal, Vector3.right) * pose;
        }
        itemRoot.localRotation = pose;
        itemRoot.localScale = display.scale * (block ? HeldBlockScale : handheld ? HandheldScale : 1f);
        itemRoot.localPosition = handheld
            ? Palm - itemRoot.localRotation * Vector3.Scale(HandleEnd, itemRoot.localScale)
            : (block ? BlockModelOrigin : ItemModelOrigin) + display.translation / 16f;
    }
}
