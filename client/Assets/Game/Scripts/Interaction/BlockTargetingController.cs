using System;
using UnityEngine;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(-100)]
public sealed class BlockTargetingController : MonoBehaviour
{
    private World world;
    private Transform player;
    private Transform cameraTransform;
    private IItemSelection itemSelection;
    private Transform highlight;
    private Transform placement;
    private GameObject regionBoundary;
    private Mesh regionMesh;
    private Material regionMaterial;
    private NetworkManager regionNetwork;
    private Vector3Int confirmedCenter;
    private int confirmedRadius;
    private float confirmedUntil;
    private int goldRadius;
    private int diamondRadius;
    private int netheriteRadius;
    private BlockHighlighter highlighter;
    private float reach;
    private bool breakingTarget;

    public bool HasTarget { get; private set; }
    public Vector3Int TargetPosition { get; private set; }
    public VoxelRaycastHit TargetHit { get; private set; }
    public BlockHighlighter Highlighter => highlighter;

    public void SetBreakingTarget(bool isBreaking) => breakingTarget = isBreaking;

    public void Initialize(World targetWorld, Transform playerTransform, Transform view,
        IItemSelection selection, Material outlineMaterial, Texture2D outlineTexture,
        Texture2D[] breakTextures, float maximumReach)
    {
        world = targetWorld != null ? targetWorld : throw new ArgumentNullException(nameof(targetWorld));
        player = playerTransform != null ? playerTransform : throw new ArgumentNullException(nameof(playerTransform));
        cameraTransform = view != null ? view : throw new ArgumentNullException(nameof(view));
        itemSelection = selection ?? throw new ArgumentNullException(nameof(selection));
        if (outlineMaterial == null) throw new ArgumentNullException(nameof(outlineMaterial));
        if (outlineTexture == null) throw new ArgumentNullException(nameof(outlineTexture));
        reach = maximumReach;

        if (highlight != null)
        {
            highlight.gameObject.SetActive(false);
            Destroy(highlight.gameObject);
        }
        if (placement != null)
        {
            placement.gameObject.SetActive(false);
            Destroy(placement.gameObject);
        }

        var highlightObject = new GameObject("Highlight Block");
        SceneManager.MoveGameObjectToScene(highlightObject, gameObject.scene);
        highlighter = highlightObject.AddComponent<BlockHighlighter>();
        highlighter.Configure(outlineMaterial, outlineTexture, breakTextures);
        highlight = highlightObject.transform;
        highlightObject.SetActive(false);

        GameObject placementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        placementObject.name = "Place Block";
        SceneManager.MoveGameObjectToScene(placementObject, gameObject.scene);
        Destroy(placementObject.GetComponent<Collider>());
        placement = placementObject.transform;
        placement.localScale = Vector3.one * 0.98f;
        MeshRenderer renderer = placementObject.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = outlineMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture("_MainTex", outlineTexture);
        renderer.SetPropertyBlock(properties);
        placementObject.SetActive(false);
        CreateRegionBoundary();
    }

    public void BindRegionEvents(NetworkManager source)
    {
        if (regionNetwork != null)
        {
            regionNetwork.RegionCreatedAtReceived -= OnRegionCreated;
            regionNetwork.RegionRulesReceived -= OnRegionRules;
            regionNetwork.SessionInterrupted -= OnSessionInterrupted;
        }
        regionNetwork = source;
        goldRadius = diamondRadius = netheriteRadius = 0;
        if (regionNetwork != null)
        {
            regionNetwork.RegionCreatedAtReceived += OnRegionCreated;
            regionNetwork.RegionRulesReceived += OnRegionRules;
            regionNetwork.SessionInterrupted += OnSessionInterrupted;
        }
    }

    private void OnSessionInterrupted()
    {
        goldRadius = diamondRadius = netheriteRadius = 0;
        confirmedUntil = 0f;
        if (regionBoundary != null) regionBoundary.SetActive(false);
    }

    private void OnRegionRules(JsonWelcomePayload payload)
    {
        if (payload == null) return;
        goldRadius = Mathf.Clamp(payload.goldRadius, 0, 64);
        diamondRadius = Mathf.Clamp(payload.diamondRadius, 0, 64);
        netheriteRadius = Mathf.Clamp(payload.netheriteRadius, 0, 64);
    }

    private void OnRegionCreated(JsonWelcomePayload payload)
    {
        if (payload == null) return;
        confirmedCenter = new Vector3Int(payload.x, payload.y, payload.z);
        confirmedRadius = Mathf.Clamp(payload.radius, 0, 64);
        confirmedUntil = confirmedRadius > 0 ? Time.unscaledTime + 5f : 0f;
    }

    private void CreateRegionBoundary()
    {
        if (regionBoundary != null) Destroy(regionBoundary);
        regionBoundary = new GameObject("Region Core Boundary", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(regionBoundary, gameObject.scene);
        // One cheap line mesh is enough to show the server's cubic claim geometry.
        var vertices = new Vector3[24];
        var indices = new int[24];
        int edge = 0;
        for (int axis = 0; axis < 3; axis++)
            for (int first = -1; first <= 1; first += 2)
                for (int second = -1; second <= 1; second += 2)
                {
                    Vector3 a = axis == 0 ? new Vector3(-.5f, first * .5f, second * .5f) :
                        axis == 1 ? new Vector3(first * .5f, -.5f, second * .5f) :
                        new Vector3(first * .5f, second * .5f, -.5f);
                    Vector3 b = a;
                    if (axis == 0) b.x = .5f;
                    else if (axis == 1) b.y = .5f;
                    else b.z = .5f;
                    vertices[edge] = a;
                    indices[edge] = edge++;
                    vertices[edge] = b;
                    indices[edge] = edge++;
                }
        regionMesh = new Mesh { name = "Region Boundary Lines" };
        regionMesh.vertices = vertices;
        regionMesh.SetIndices(indices, MeshTopology.Lines, 0);
        regionBoundary.GetComponent<MeshFilter>().sharedMesh = regionMesh;
        Shader shader = Shader.Find("Sprites/Default");
        regionMaterial = new Material(shader != null ? shader :
            placement.GetComponent<MeshRenderer>().sharedMaterial.shader)
            { color = new Color(.15f, 1f, .8f, .65f) };
        MeshRenderer renderer = regionBoundary.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = regionMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        regionBoundary.SetActive(false);
    }

    private int RadiusForTier(string tier) => tier == "gold" ? goldRadius :
        tier == "diamond" ? diamondRadius : tier == "netherite" ? netheriteRadius : 0;

    private int SelectedCoreRadius()
    {
        Inventory inventory = itemSelection as Inventory;
        InventoryItem selected = inventory?.GetSelectedInventoryBlock();
        string tier = selected?.Item == Items.GoldBlock ? "gold" :
            selected?.Item == Items.DiamondBlock ? "diamond" :
            selected?.Item == Items.NetheriteBlock ? "netherite" : null;
        if (tier == null || selected.Components?.Values == null ||
            !selected.Components.Values.TryGetValue("game:region_core", out ItemTagValue tag) ||
            tag == null || tag.Type != ItemTagType.String || tag.StringValue != tier) return 0;
        return RadiusForTier(tier);
    }

    private void ShowBoundary(Vector3Int center, int radius)
    {
        if (regionBoundary == null) return;
        regionBoundary.transform.position = center + Vector3.one * .5f;
        regionBoundary.transform.localScale = Vector3.one * (radius * 2 + 1);
        regionBoundary.SetActive(true);
    }

    public void UpdateTarget()
    {
        HasTarget = false;
        if (world == null || cameraTransform == null) return;
        bool showConfirmed = Time.unscaledTime < confirmedUntil;
        if (showConfirmed) ShowBoundary(confirmedCenter, confirmedRadius);
        else if (regionBoundary != null) regionBoundary.SetActive(false);
        bool placing = IsPlaceable(itemSelection.SelectedItem);
        if (VoxelRaycaster.Raycast(world, new Ray(cameraTransform.position, cameraTransform.forward), reach,
                out VoxelRaycastHit hit))
        {
            Vector3Int target = hit.Position;
            HasTarget = true;
            TargetPosition = target;
            TargetHit = hit;
            if (placing)
            {
                highlight.position = target;
                byte targetId = VoxelUtils.GetBlockID(hit.Voxel);
                bool targetIsPlant = BlockRegistry.Types.TryGetValue((Items)targetId, out BlockType targetType) &&
                                     targetType.Category == BlockCategory.Plant;
                Vector3Int placeBlock = BlockTargetingRules.ResolvePlacement(target, hit.Point, hit.Normal, targetIsPlant);
                Vector3Int feet = Vector3Int.FloorToInt(player.position);
                bool canPlace = placeBlock.y <= 126 && feet != placeBlock && feet + Vector3Int.up != placeBlock &&
                                world.IsVoxelInWorld(placeBlock) && !world.CheckForVoxel(placeBlock);
                if (canPlace) placement.position = placeBlock + Vector3.one * 0.5f;
                placement.gameObject.SetActive(canPlace);
                if (!showConfirmed && canPlace)
                {
                    int radius = SelectedCoreRadius();
                    if (radius > 0) ShowBoundary(placeBlock, radius);
                }
            }
            else
            {
                placement.gameObject.SetActive(false);
            }

            if (!placing || breakingTarget)
            {
                byte id = VoxelUtils.GetBlockID(hit.Voxel);
                byte state = VoxelUtils.GetBlockState(hit.Voxel);
                if (!highlight.gameObject.activeSelf || Vector3Int.FloorToInt(highlight.position) != target ||
                    highlighter.blockId != id || highlighter.blockState != state)
                {
                    highlight.position = target;
                    highlighter.blockId = id;
                    highlighter.blockState = state;
                    highlighter.UpdateMesh();
                }
                highlight.gameObject.SetActive(true);
            }
            else
            {
                highlight.gameObject.SetActive(false);
            }
        }
        else
        {
            highlight.gameObject.SetActive(false);
            placement.gameObject.SetActive(false);
        }
    }

    private static bool IsPlaceable(Items item)
    {
        return item == Items.Dynamite ||
               BlockRegistry.Types.TryGetValue(item, out BlockType block) && block.place != null;
    }

    private void Update() => UpdateTarget();

    private void OnDisable()
    {
        HasTarget = false;
        if (highlight != null) highlight.gameObject.SetActive(false);
        if (placement != null) placement.gameObject.SetActive(false);
        if (regionBoundary != null) regionBoundary.SetActive(false);
    }

    private void OnDestroy()
    {
        if (highlight != null) Destroy(highlight.gameObject);
        if (placement != null) Destroy(placement.gameObject);
        if (regionNetwork != null)
        {
            regionNetwork.RegionCreatedAtReceived -= OnRegionCreated;
            regionNetwork.RegionRulesReceived -= OnRegionRules;
            regionNetwork.SessionInterrupted -= OnSessionInterrupted;
        }
        if (regionBoundary != null) Destroy(regionBoundary);
        if (regionMesh != null) Destroy(regionMesh);
        if (regionMaterial != null) Destroy(regionMaterial);
    }

}
