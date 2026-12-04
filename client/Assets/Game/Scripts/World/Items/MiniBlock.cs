using System.Collections.Generic;
using UnityEngine;

public class MiniBlock : MonoBehaviour
{
    public Items Block;
    public int BlockCount = 1;
    public string id = "MiniBlock";
    public bool IsRotating = true;

    public SpriteToVoxel voxelRenderer;
    [SerializeField] private Collider selfCollider;
    public Player playerpickcd;

    public World World;
    private Inventory inventory;
    private bool serverAuthoritative;
    private bool persistedAtRest;
    private DropMotionRules.State remoteMotion;
    private bool hasRemoteMotion;
    private float remoteStepAccumulator;
    public bool IsServerAuthoritative => serverAuthoritative;
    public long ExpiresAtUnixMilliseconds { get; private set; }

    public void Initialize(World world, Inventory receiverInventory, long expiresAtUnixMilliseconds = 0)
    {
        World = world;
        inventory = receiverInventory;
        ExpiresAtUnixMilliseconds = expiresAtUnixMilliseconds > 0
            ? expiresAtUnixMilliseconds
            : System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000;
    }

    public void InitializeRemoteDrop(World world, uint entityId)
    {
        World = world;
        inventory = null;
        serverAuthoritative = true;
        id = entityId.ToString();
    }

    public void SetRemoteMotion(Vector3 position, Vector3 motionVelocity, bool resting)
    {
        if (!serverAuthoritative) return;
        remoteMotion = new DropMotionRules.State { Position = position, Velocity = motionVelocity, Resting = resting };
        hasRemoteMotion = true;
        if (Vector3.Distance(transform.position, position) > 1.5f || resting)
            transform.position = position;
    }

    // ---- Gravity / falling ----
    private float gravity = -32f;
    private Vector3 velocity;
    private bool justSpawned = true;

    public bool isMerging = false;
    public bool cantake = false;

    private static readonly Vector2[] QUAD_UV =
    {
        new(0, 0),
        new(0, 1),
        new(1, 0),
        new(1, 1)
    };
    private static readonly HashSet<Items> ReportedFallbackItems = new();

    private void Awake()
    {
        // if (selfCollider == null) selfCollider = GetComponent<Collider>();
        playerpickcd = null;
        voxelRenderer ??= GetComponentInChildren<SpriteToVoxel>(true);
    }

    private void Start()
    {
        if (!serverAuthoritative)
            StartCoroutine(ExpireAfterRemainingLifetime());
        transform.rotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
    }

    private void Update()
    {
        if (IsRotating)
            transform.Rotate(Vector3.up, 100f * Time.deltaTime, Space.Self);

        if (serverAuthoritative)
        {
            if (hasRemoteMotion && !remoteMotion.Resting)
            {
                remoteStepAccumulator = Mathf.Min(.2f, remoteStepAccumulator + Time.deltaTime);
                while (remoteStepAccumulator >= .05f)
                {
                    remoteMotion = DropMotionRules.Step(remoteMotion, World);
                    remoteStepAccumulator -= .05f;
                }
            }
            if (hasRemoteMotion)
                transform.position = Vector3.MoveTowards(transform.position, remoteMotion.Position,
                    Mathf.Max(1f, Vector3.Distance(transform.position, remoteMotion.Position) * 12f) * Time.deltaTime);
            return;
        }
        if (!justSpawned)
            ApplyGravity();
        else
            justSpawned = false;
    }

    // --- Гравитация ---
    private void ApplyGravity()
    {
        Vector3 checkPos = transform.position + Vector3.down * 0.2f;
        Vector3Int blockBelow = Vector3Int.FloorToInt(checkPos);

        bool hasBlockBelow = false;

        if (World != null && World.IsVoxelInWorld(blockBelow))
        {
            ushort voxel = World.GetVoxel(blockBelow);
            byte blockID = VoxelUtils.GetBlockID(voxel);
            if (blockID != 0)
                hasBlockBelow = true;
        }

        if (hasBlockBelow)
        {
            velocity.y = 0f;
            if (!serverAuthoritative && !persistedAtRest)
            {
                persistedAtRest = true;
                OfflineDropPersistence.Track(this);
            }
        }
        else
        {
            velocity.y += gravity * Time.deltaTime;
        }

        transform.position += velocity * Time.deltaTime;
    }

    public void timer()
    {
        isMerging = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.name == "Player")
        {
            if (serverAuthoritative) return;
            var p = other.GetComponent<Player>();
            if (p != null && (p.IsDead || p.playerPickupCooldown)) return;

            if (inventory == null || !inventory.CanFitItem(Block, BlockCount))
                return;

            

            OfflineDropPersistence.Remove(id);
            Destroy(gameObject);
            inventory.AddMultiple(Block, BlockCount);
        }
        else if (other.CompareTag("Drop"))
        {
            if (serverAuthoritative) return;
            Invoke(nameof(timer), 0.001f);
            if (isMerging) return;

            MiniBlock otherBlock = other.GetComponent<MiniBlock>();

            if (otherBlock != null && otherBlock != this && otherBlock.Block == this.Block)
            {
                if (otherBlock.isMerging) return;

                MiniBlock receiver = this.GetEntityId().CompareTo(otherBlock.GetEntityId()) < 0 ? this : otherBlock;
                MiniBlock donor = receiver == this ? otherBlock : this;
                int maxStack = ItemRegistry.Types.TryGetValue(receiver.Block, out ItemType type)
                    ? Mathf.Max(1, type.MaxStackSize)
                    : StackTypes.Default;
                int transferred = Mathf.Min(maxStack - receiver.BlockCount, donor.BlockCount);
                if (transferred <= 0) return;

                receiver.isMerging = true;
                donor.isMerging = true;

                receiver.GetComponent<Collider>().enabled = false;
                donor.GetComponent<Collider>().enabled = false;

                receiver.BlockCount += transferred;
                donor.BlockCount -= transferred;
                OfflineDropPersistence.Track(receiver);
                receiver.GetComponent<Collider>().enabled = true;
                if (donor.BlockCount == 0)
                {
                    OfflineDropPersistence.Remove(donor.id);
                    Destroy(donor.gameObject);
                }
                else
                {
                    OfflineDropPersistence.Track(donor);
                    donor.GetComponent<Collider>().enabled = true;
                    donor.isMerging = false;
                }
            }
        }
    }

    private void OnDestroy()
    {
        if (TryGetComponent(out MeshFilter mf) && mf.mesh != null)
            Destroy(mf.mesh);
    }

    private System.Collections.IEnumerator ExpireAfterRemainingLifetime()
    {
        long remaining = ExpiresAtUnixMilliseconds - System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (remaining > 0) yield return new WaitForSecondsRealtime(remaining / 1000f);
        OfflineDropPersistence.Remove(id);
        Destroy(gameObject);
    }

    public void GenerateMeshFromBlock()
    {
        if (World == null) return;

        // ===== Item branch (sprite→voxel) оставил как было =====
        bool renderBlockAsItem = BlockRegistry.Types.TryGetValue(Block, out var displayBlock) &&
            displayBlock.Category == BlockCategory.Door;
        if (ItemRegistry.Types.TryGetValue(Block, out var itemType) || renderBlockAsItem)
        {
            MeshFilter meshFilter = GetComponent<MeshFilter>();
            if (meshFilter != null)
            {
                if (meshFilter.mesh != null)
                    Destroy(meshFilter.mesh);

                meshFilter.mesh = null;
            }

            if (!TryRenderItemDrop())
                RenderFallbackDrop();
            return;
        }

        // ===== Block branch (Texture2DArray / uv2.x) =====
        if (!BlockRegistry.Types.TryGetValue(Block, out var blockType))
        {
            RenderFallbackDrop();
            return;
        }

        List<Vector3> vertices = new();
        List<int> triangles = new();
        List<Vector2> uvs = new();
        List<Vector2> uv2 = new();
        List<Vector2> uv3 = new();
        List<Color> colors = new();

        int vertexIndex = 0;

        Vector3 position = Vector3.zero;
        byte blockState = 0;

        Vector3[] verts = blockType.Verts[0];

        if (blockType.Category == BlockCategory.Slab && blockState < blockType.Verts.Length)
        {
            verts = blockType.Verts[blockState];
        }
        else if (blockType.Category == BlockCategory.Door)
        {
            bool isOpened = blockState >= 8;
            int add = isOpened ? 1 : 0;
            verts = blockType.Verts[(blockState + add) % 4];
        }
        else if (blockType.Category == BlockCategory.Plant)
        {
            float size = 1f;
            float height = 1f;
            float half = size / 2f;
            Vector3 center = position;

            Vector3[] plane1 =
            {
                center + new Vector3(-half, 0, -half),
                center + new Vector3(-half, height, -half),
                center + new Vector3( half, 0,  half),
                center + new Vector3( half, height,  half)
            };

            Vector3[] plane2 =
            {
                center + new Vector3(-half, 0,  half),
                center + new Vector3(-half, height,  half),
                center + new Vector3( half, 0, -half),
                center + new Vector3( half, height, -half)
            };

            AddGrassQuad(plane1);
            AddGrassQuad(plane2);

            FinalizeMesh();
            return;
        }

        for (int face = 0; face < 6; face++)
        {
            Vector3 v0 = position + verts[VoxelData.VoxelTris[face, 0]] - Vector3.one * 0.5f;
            Vector3 v1 = position + verts[VoxelData.VoxelTris[face, 1]] - Vector3.one * 0.5f;
            Vector3 v2 = position + verts[VoxelData.VoxelTris[face, 2]] - Vector3.one * 0.5f;
            Vector3 v3 = position + verts[VoxelData.VoxelTris[face, 3]] - Vector3.one * 0.5f;

            vertices.Add(v0);
            vertices.Add(v1);
            vertices.Add(v2);
            vertices.Add(v3);

            int textureId = blockType.FaceTextures[0][face];
            int overlayTextureId = blockType.FaceOverlayTextures[0][face];
            byte overlayTint = blockType.FaceOverlayTints[0][face];

            // UV = 0..1
            uvs.AddRange(QUAD_UV);

            // UV2.x = textureId
            for (int i = 0; i < 4; i++)
            {
                uv2.Add(new Vector2(textureId, blockType.FaceTints[0][face]));
                uv3.Add(new Vector2(overlayTextureId + 1, overlayTint));
                // чтобы не было чёрного из-за GlobalLightLevel/AO в шейдере
                colors.Add(new Color(1f, 1f, 1f, -1f));
            }

            triangles.Add(vertexIndex);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 3);

            vertexIndex += 4;
        }

        FinalizeMesh();

        // ===== helpers =====

        void AddGrassQuad(Vector3[] quadVerts)
        {
            int texId = blockType.FaceTextures[0][0];
            int overlayTexId = blockType.FaceOverlayTextures[0][0];
            byte overlayTint = blockType.FaceOverlayTints[0][0];

            // front
            vertices.AddRange(quadVerts);
            uvs.AddRange(QUAD_UV);
            for (int i = 0; i < 4; i++)
            {
                uv2.Add(new Vector2(texId, blockType.FaceTints[0][0]));
                uv3.Add(new Vector2(overlayTexId + 1, overlayTint));
                colors.Add(new Color(1f, 1f, 1f, -1f));
            }
            triangles.AddRange(new int[]
            {
                vertexIndex, vertexIndex + 2, vertexIndex + 1,
                vertexIndex + 1, vertexIndex + 2, vertexIndex + 3
            });
            vertexIndex += 4;

            // back
            vertices.AddRange(quadVerts);
            uvs.AddRange(QUAD_UV);
            for (int i = 0; i < 4; i++)
            {
                uv2.Add(new Vector2(texId, blockType.FaceTints[0][0]));
                uv3.Add(new Vector2(overlayTexId + 1, overlayTint));
                colors.Add(new Color(1f, 1f, 1f, -1f));
            }
            triangles.AddRange(new int[]
            {
                vertexIndex + 2, vertexIndex + 0, vertexIndex + 1,
                vertexIndex + 2, vertexIndex + 1, vertexIndex + 3
            });
            vertexIndex += 4;
        }

        void FinalizeMesh()
        {
            MeshFilter meshFilter = GetComponent<MeshFilter>();
            if (meshFilter == null)
            {
                ReportFallback("у префаба отсутствует MeshFilter");
                return;
            }
            Mesh mesh = meshFilter.mesh;

            if (mesh == null)
            {
                mesh = new Mesh();
                meshFilter.mesh = mesh;
            }
            else
            {
                mesh.Clear();
            }

            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uv2);
            mesh.SetUVs(2, uv3);
            mesh.SetColors(colors);
            mesh.RecalculateNormals();

            MeshRenderer meshRenderer = GetComponent<MeshRenderer>();
            BlockDisplayMeshBuilder.BindTextureArray(meshRenderer);
        }
    }

    private bool TryRenderItemDrop()
    {
        Texture texture = ItemIconResolver.Resolve(Block);
        SpriteToVoxel renderer = voxelRenderer ?? GetComponentInChildren<SpriteToVoxel>(true);
        if (texture == null || renderer == null)
        {
            ReportFallback(texture == null ? "не найдена иконка" : "не найден SpriteToVoxel");
            return false;
        }

        try
        {
            voxelRenderer = renderer;
            renderer.sourceTexture = texture;
            renderer.GenerateVoxelSprite();
            ItemHandRendering.Apply(renderer.gameObject);
            return true;
        }
        catch (System.Exception exception)
        {
            ReportFallback(exception.GetType().Name);
            return false;
        }
    }

    private void RenderFallbackDrop()
    {
        ReportFallback("использован резервный куб");
        if (!BlockDisplayMeshBuilder.Build(gameObject, Items.Dirt))
            Debug.LogWarning($"Cannot render fallback drop for item {(int)Block} ({Block})");
    }

    private void ReportFallback(string reason)
    {
        if (ReportedFallbackItems.Add(Block))
            Debug.LogWarning($"Drop {(int)Block} ({Block}) rendered with fallback: {reason}");
    }
}
