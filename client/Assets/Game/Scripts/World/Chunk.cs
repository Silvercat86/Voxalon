using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LZStringCSharp;

public class Chunk
{
    public ChunkCoord Coord;

    private MeshRenderer _meshRenderer;
    private MeshFilter _meshFilter;
    public GameObject _chunkObject;

    private World _world;

    // ============================
    // Original mesh fields (kept to avoid breaking references)
    // ============================
    private List<Vector3> _vertices = new List<Vector3>();
    private List<int> _triangles = new List<int>();
    private List<Vector2> _uvs = new List<Vector2>();
    private List<Vector2> _uv2 = new List<Vector2>();
    private List<Vector2> _uv3 = new List<Vector2>();
    private List<Color> colors = new List<Color>();

    // ============================
    // Slice mesh system (8 Y-levels per slice)
    // ============================
    private const int SLICE_HEIGHT = 8;
    private static readonly int SLICE_COUNT = VoxelData.ChunkHeight / SLICE_HEIGHT;

    private sealed class SliceMeshData
    {
        public int vertexIndex;
        public bool hasAmbientOcclusion;
        public List<Vector3> vertices;
        public List<int> triangles;
        public List<Vector2> uvs;
        public List<Vector2> uv2;
        public List<Vector2> uv3;
        public List<Color> colors;

        public void EnsureBuffers()
        {
            if (vertices != null) return;
            // Keep the old working capacity for a visible section. Starting at
            // 256 caused repeated list growth while a chunk was first meshed.
            vertices = new List<Vector3>(4096);
            triangles = new List<int>(6144);
            uvs = new List<Vector2>(4096);
            uv2 = new List<Vector2>(4096);
            uv3 = new List<Vector2>(4096);
            colors = new List<Color>(4096);
        }

        public void Clear()
        {
            vertexIndex = 0;
            vertices?.Clear();
            triangles?.Clear();
            uvs?.Clear();
            uv2?.Clear();
            uv3?.Clear();
            colors?.Clear();
        }

        public void ReleaseEmptyBuffers()
        {
            if (vertices == null) return;
            if (vertices.Count == 0)
            {
                vertices = null;
                triangles = null;
                uvs = null;
                uv2 = null;
                uv3 = null;
                colors = null;
                return;
            }

        }
    }

    private readonly SliceMeshData[] _sliceData = new SliceMeshData[SLICE_COUNT];
    private readonly bool[] _dirtySlices = new bool[SLICE_COUNT];
    private readonly int[] _sliceRevisions = new int[SLICE_COUNT];

    // Active slice buffer for helper methods (so we keep method names)
    private SliceMeshData _activeSlice;

    private static int GetSliceIndex(int y)
    {
        // y / 8
        return y / SLICE_HEIGHT;
    }

    private static int SliceYMin(int slice) => slice * SLICE_HEIGHT;
    private static int SliceYMaxExclusive(int slice) => Mathf.Min(VoxelData.ChunkHeight, (slice + 1) * SLICE_HEIGHT);

    // Mark slice dirty; also mark neighbor slice if change touches boundary between slices (faces cross slice boundary)
    private void MarkSliceDirty(int y)
    {
        int s = GetSliceIndex(y);
        if (s < 0 || s >= SLICE_COUNT) return;

        SetSliceDirty(s);

        // If block is on slice boundary, adjacent slice can be affected (neighbor faces / AO / transparency checks)
        int localY = y % SLICE_HEIGHT;

        if (localY == 0 && s > 0) SetSliceDirty(s - 1);
        if (localY == SLICE_HEIGHT - 1 && s + 1 < SLICE_COUNT) SetSliceDirty(s + 1);
    }

    private void SetSliceDirty(int slice)
    {
        _dirtySlices[slice] = true;
        _sliceRevisions[slice]++;
    }

    public ChunkVoxelStorage VoxelStorage { get; } =
        new ChunkVoxelStorage(VoxelData.ChunkWidth, VoxelData.ChunkHeight);

    // Transitional compatibility view. Mesh code reads storage through this
    // array until it is moved to a dedicated renderer in the next slices.
    public ushort[,,] VoxelMap
    {
        get => VoxelStorage.Voxels;
        set => VoxelStorage.Replace(value);
    }

    public Queue<VoxelMod> Modifications = new Queue<VoxelMod>();
    public bool IsVoxelMapPopulated;

    private bool _isActive;
    private bool _isLoaded = false;
    public bool IsSaveDirty { get; private set; }
    public bool isCreated = false;
    public bool needToUpdate;
    public bool IsUpdating = false;

    public int BiomeID;
    public float[,] terrainMap = new float[VoxelData.ChunkWidth, VoxelData.ChunkWidth];
    public RuntimeBiome[,] biomeMap = new RuntimeBiome[VoxelData.ChunkWidth, VoxelData.ChunkWidth];

    private Dictionary<byte, BlockType> blockTypes = new Dictionary<byte, BlockType>();

    // =================== Voxel AO ===================
    public static bool AmbientOcclusionEnabled = true;

    public static void SetAmbientOcclusion(bool enabled, bool rebuildAll = true)
    {
        AmbientOcclusionEnabled = enabled;
        // Existing AO colors change appearance without a mesh upload. Sections
        // built while AO was off need their colors filled in when it is enabled.
        World.Instance?.ApplyAmbientOcclusion(enabled);
        if (enabled && rebuildAll)
            World.Instance?.RebuildMissingAmbientOcclusion();
    }

    public static void EnableShadows(bool rebuildAll = true) => SetAmbientOcclusion(true, rebuildAll);
    public static void DisableShadows(bool rebuildAll = true) => SetAmbientOcclusion(false, rebuildAll);

    static readonly float[] AO_LUT = { 1.00f, 0.83f, 0.67f, 0.50f };

    bool IsSolidLocal(int lx, int ly, int lz)
    {
        if (ly < 0 || ly >= VoxelData.ChunkHeight) return false;

        BlockType bt = null;

        if (!IsVoxelInChunk(lx, ly, lz))
        {
            Vector3 wp = new Vector3(lx, ly, lz) + Position;
            byte id = _world.GetVoxelID(wp);
            bt = GetBlockType(id);
        }
        else
        {
            byte id = VoxelUtils.GetBlockID(VoxelMap[lx, ly, lz]);
            bt = GetBlockType(id);
        }

        return (bt != null && bt.Category == BlockCategory.Solid);
    }

    float ComputeAO(Vector3Int basePos, Vector3 faceN, Vector3 vCorner)
    {
        if (!AmbientOcclusionEnabled)
            return 1f;

        Vector3Int uAxis, vAxis, nAxis;

        if (Mathf.Abs(faceN.z) > 0.5f)
        {         // front/back: u=X, v=Y
            uAxis = new Vector3Int(1, 0, 0);
            vAxis = new Vector3Int(0, 1, 0);
            nAxis = new Vector3Int(0, 0, (faceN.z > 0) ? 1 : -1);
        }
        else if (Mathf.Abs(faceN.x) > 0.5f)
        {    // left/right: u=Z, v=Y
            uAxis = new Vector3Int(0, 0, 1);
            vAxis = new Vector3Int(0, 1, 0);
            nAxis = new Vector3Int((faceN.x > 0) ? 1 : -1, 0, 0);
        }
        else
        {                                   // top/bottom: u=X, v=Z
            uAxis = new Vector3Int(1, 0, 0);
            vAxis = new Vector3Int(0, 0, 1);
            nAxis = new Vector3Int(0, (faceN.y > 0) ? 1 : -1, 0);
        }

        int uSign, vSign;
        if (Mathf.Abs(faceN.z) > 0.5f)
        {
            uSign = ((vCorner.x - basePos.x) < 0.5f) ? -1 : 1;
            vSign = ((vCorner.y - basePos.y) < 0.5f) ? -1 : 1;
        }
        else if (Mathf.Abs(faceN.x) > 0.5f)
        {
            uSign = ((vCorner.z - basePos.z) < 0.5f) ? -1 : 1;
            vSign = ((vCorner.y - basePos.y) < 0.5f) ? -1 : 1;
        }
        else
        {
            uSign = ((vCorner.x - basePos.x) < 0.5f) ? -1 : 1;
            vSign = ((vCorner.z - basePos.z) < 0.5f) ? -1 : 1;
        }

        Vector3Int sideA = basePos + nAxis + uAxis * uSign;
        Vector3Int sideB = basePos + nAxis + vAxis * vSign;
        Vector3Int corner = basePos + nAxis + uAxis * uSign + vAxis * vSign;

        bool a = IsSolidLocal(sideA.x, sideA.y, sideA.z);
        bool b = IsSolidLocal(sideB.x, sideB.y, sideB.z);
        bool c = IsSolidLocal(corner.x, corner.y, corner.z);

        int occ = (a && b) ? 3 : ((a ? 1 : 0) + (b ? 1 : 0) + (c ? 1 : 0));
        return AO_LUT[occ];
    }

    /// <summary>Give a standalone block display mesh the same AO and local light as its chunk faces.</summary>
    public void ApplyBlockVertexLighting(Mesh mesh, Vector3Int worldCell, Items block)
    {
        if (mesh == null || mesh.vertexCount != 24 ||
            !BlockRegistry.Types.TryGetValue(block, out BlockType blockType)) return;

        Vector3Int basePos = worldCell - Vector3Int.FloorToInt(Position);
        Vector3[] verts = blockType.Verts[0];
        var shaded = new Color[24];
        for (int face = 0; face < 6; face++)
        for (int corner = 0; corner < 4; corner++)
        {
            float ao = blockType.Category == BlockCategory.Solid
                ? ComputeAO(basePos, VoxelData.FaceChecks[face],
                    basePos + verts[VoxelData.VoxelTris[face, corner]])
                : 1f;
            shaded[face * 4 + corner] = new Color(ao, ao, ao, 0f);
        }
        mesh.colors = shaded;
    }
    // =================================================

    public Chunk(ChunkCoord coord, World world, bool generateOnLoad, bool _unused = false)
    {
        // NOTE: kept overload-safe constructor signature (if any external code had variants).
        Coord = coord;
        _world = world;
        _isActive = true;

        for (int i = 0; i < SLICE_COUNT; i++)
            _sliceData[i] = new SliceMeshData();

        if (generateOnLoad)
        {
            Init();
        }
    }

    // Backwards-compatible original constructor signature
    public Chunk(ChunkCoord coord, World world, bool generateOnLoad)
    {
        Coord = coord;
        _world = world;
        _isActive = true;

        for (int i = 0; i < SLICE_COUNT; i++)
            _sliceData[i] = new SliceMeshData();

        if (generateOnLoad)
        {
            Init();
        }
    }

    public bool IsActive
    {
        get { return _isActive; }
        set
        {
            _isActive = value;
            if (_chunkObject != null)
            {
                _chunkObject.SetActive(value);
            }
        }
    }

    public Vector3 Position
    {
        get
        {
            if (_chunkObject != null)
            {
                return _chunkObject.transform.position;
            }
            else
            {
                return new Vector3(Coord.x * VoxelData.ChunkWidth, 0, Coord.z * VoxelData.ChunkWidth);
            }
        }
    }

    public void Init()
    {
        _chunkObject = new GameObject();
        _chunkObject.transform.SetParent(_world.transform);
        _chunkObject.transform.position = new Vector3(Coord.x * VoxelData.ChunkWidth, 0, Coord.z * VoxelData.ChunkWidth);
        _chunkObject.name = "Chunk " + Coord.x + ", " + Coord.z;
        _chunkObject.layer = LayerMask.NameToLayer("World");
        _meshFilter = _chunkObject.AddComponent<MeshFilter>();
        _meshRenderer = _chunkObject.AddComponent<MeshRenderer>();

        _meshRenderer.sharedMaterial = _world.Material;

        _world.StartCoroutine(InitRoutine());
    }

    private IEnumerator InitRoutine()
    {
        string key = "Chunk" + Coord.x + "_" + Coord.z;

        for (int x = 0; x < VoxelData.ChunkWidth; x++)
            for (int z = 0; z < VoxelData.ChunkWidth; z++)
                terrainMap[x, z] = -1f;

        yield return null;
    }

    private void UpdateSurroundingVoxels(int x, int y, int z)
    {
        Vector3 voxel = new Vector3(x, y, z);

        for (int p = 0; p < 6; p++)
        {
            Vector3 currentVoxel = voxel + VoxelData.FaceChecks[p];

            if (!IsVoxelInChunk((int)currentVoxel.x, (int)currentVoxel.y, (int)currentVoxel.z))
            {
                Chunk chunk = _world.GetChunkFromVector3(currentVoxel + Position);
                if (chunk != null)
                {
                    int worldY = Mathf.FloorToInt((currentVoxel + Position).y);
                    chunk.MarkSliceDirtyFromWorldY(worldY);
                    chunk.UpdateChunk();
                }

            }
        }
    }

    private bool IsVoxelInChunk(int x, int y, int z)
    {
        if (x < 0 || x > VoxelData.ChunkWidth - 1 || y < 0 || y > VoxelData.ChunkHeight - 1 || z < 0 || z > VoxelData.ChunkWidth - 1)
        {
            return false;
        }

        return true;
    }

    #region Mesh Generating

    public void DisposeMeshes()
    {
        if (_meshFilter != null)
        {
            if (_meshFilter.sharedMesh != null)
                UnityEngine.Object.Destroy(_meshFilter.sharedMesh);
            _meshFilter.sharedMesh = null;
        }

        // Clear combined buffers
        _vertices.Clear();
        _triangles.Clear();
        _uvs.Clear();
        _uv2.Clear();
        _uv3.Clear();
        colors.Clear();

        // Clear slice buffers
        for (int i = 0; i < SLICE_COUNT; i++)
        {
            _sliceData[i]?.Clear();
            SetSliceDirty(i);
        }
    }

    public void DestroyChunkObject()
    {
        DisposeMeshes();
        if (_chunkObject != null)
        {
            UnityEngine.Object.Destroy(_chunkObject);
            _chunkObject = null;
        }
    }

    public IEnumerator UpdateChunkCoroutine(bool fullUpdate= false)
    {
        IsUpdating = true;
        double meshMilliseconds = 0d;
        yield return ApplyQueuedModificationsCoroutine();
        if (!_world.IsCurrentChunk(this))
        {
            IsUpdating = false;
            yield break;
        }

        if (fullUpdate)
        {
            MarkAllSlicesDirty();
        }

        bool rebuilt = false;
        for (int s = 0; s < SLICE_COUNT; s++)
        {
            if (!_world.IsCurrentChunk(this))
            {
                IsUpdating = false;
                yield break;
            }
            if (_dirtySlices[s])
            {
                rebuilt = true;
                yield return RebuildSliceCoroutine(s, elapsed => meshMilliseconds += elapsed);
                yield return null;
            }
        }

        if (rebuilt)
        {
            double stageStart = _world.BeginChunkWorkFrame();
            while (_world.ShouldYieldChunkMeshWork(stageStart))
            {
                yield return null;
                stageStart = _world.BeginChunkWorkFrame();
            }
            if (!_world.IsCurrentChunk(this))
            {
                IsUpdating = false;
                yield break;
            }

            long applyStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            using (ClientPerformanceDiagnostics.ChunkMeshApply.Auto())
                ApplyMeshData();
            meshMilliseconds += (System.Diagnostics.Stopwatch.GetTimestamp() - applyStarted) * 1000d /
                                System.Diagnostics.Stopwatch.Frequency;
            ClientPerformanceDiagnostics.RecordChunkMeshBuild(meshMilliseconds);
        }
        IsUpdating = false;
    }

    public void MarkAllSlicesDirty()
    {
        for (int i = 0; i < SLICE_COUNT; i++)
            SetSliceDirty(i);
    }

    public bool HasDirtySlices
    {
        get
        {
            for (int i = 0; i < SLICE_COUNT; i++)
                if (_dirtySlices[i]) return true;
            return false;
        }
    }

    public bool MarkSlicesWithoutAmbientOcclusionDirty()
    {
        bool changed = false;
        for (int i = 0; i < SLICE_COUNT; i++)
        {
            SliceMeshData slice = _sliceData[i];
            if (slice.hasAmbientOcclusion || slice.vertices == null || slice.vertices.Count == 0)
                continue;
            SetSliceDirty(i);
            changed = true;
        }
        return changed;
    }

    // A neighboring chunk can affect only faces and AO at this edge or corner.
    // Empty vertical sections have no mesh to invalidate.
    public bool MarkBoundarySlicesDirty(int dx, int dz)
    {
        if (!IsVoxelMapPopulated || (dx == 0 && dz == 0)) return false;

        int last = VoxelData.ChunkWidth - 1;
        int xMin = dx < 0 ? 0 : dx > 0 ? last : 0;
        int xMax = dx == 0 ? last : xMin;
        int zMin = dz < 0 ? 0 : dz > 0 ? last : 0;
        int zMax = dz == 0 ? last : zMin;
        bool changed = false;

        for (int y = 0; y < VoxelData.ChunkHeight; y++)
        {
            bool hasBoundaryVoxel = false;
            for (int x = xMin; x <= xMax && !hasBoundaryVoxel; x++)
            for (int z = zMin; z <= zMax; z++)
            {
                if (VoxelMap[x, y, z] == 0) continue;
                hasBoundaryVoxel = true;
                break;
            }

            if (!hasBoundaryVoxel) continue;
            MarkSliceDirty(y);
            changed = true;
        }

        return changed;
    }

    public void UpdateChunk(bool lazyMode = false,bool fullUpdate = false)
    {
        if (fullUpdate)
            MarkAllSlicesDirty();
        needToUpdate = true;
    }

    private IEnumerator ApplyQueuedModificationsCoroutine()
    {
        double stageStart = _world.BeginChunkWorkFrame();
        int batchCount = 0;
        while (Modifications.Count > 0)
        {
            VoxelMod v = Modifications.Dequeue();

            // FIX: do NOT mutate v.Position (was: v.Position -= Position)
            Vector3 local = v.Position - Position;

            int lx = (int)local.x;
            int ly = (int)local.y;
            int lz = (int)local.z;

            if (!IsVoxelInChunk(lx, ly, lz))
                continue;

            // Keep same behavior as before (BlockId only). If VoxelMod contains composed ushort in BlockId, cast keeps it.
            VoxelMap[lx, ly, lz] = (ushort)v.BlockId;

            MarkSliceDirty(ly);
            if (++batchCount >= 16)
            {
                batchCount = 0;
                if (_world.ShouldYieldChunkMeshWork(stageStart))
                {
                    yield return null;
                    if (!_world.IsCurrentChunk(this))
                        yield break;
                    stageStart = _world.BeginChunkWorkFrame();
                }
            }
        }
    }

    private IEnumerator RebuildSliceCoroutine(int slice, Action<double> recordElapsed)
    {
        if (slice < 0 || slice >= SLICE_COUNT) yield break;
        int revision = _sliceRevisions[slice];

        SliceMeshData sd = _sliceData[slice];
        sd.Clear();

        _activeSlice = sd;

        int yMin = SliceYMin(slice);
        int yMax = SliceYMaxExclusive(slice);
        double stageStart = _world.BeginChunkWorkFrame();

        for (int y = yMin; y < yMax; y++)
        {
            for (int x = 0; x < VoxelData.ChunkWidth; x++)
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                using (ClientPerformanceDiagnostics.ChunkMeshBuild.Auto())
                {
                    for (int z = 0; z < VoxelData.ChunkWidth; z++)
                    {
                        if (VoxelMap[x, y, z] != 0)
                            UpdateMeshData(new Vector3(x, y, z));
                    }
                }
                recordElapsed((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d /
                              System.Diagnostics.Stopwatch.Frequency);
                if (_world.ShouldYieldChunkMeshWork(stageStart))
                {
                    yield return null;
                    if (!_world.IsCurrentChunk(this))
                    {
                        _activeSlice = null;
                        yield break;
                    }
                    stageStart = _world.BeginChunkWorkFrame();
                }
            }
        }

        sd.hasAmbientOcclusion = AmbientOcclusionEnabled;
        sd.ReleaseEmptyBuffers();
        _activeSlice = null;
        if (_sliceRevisions[slice] == revision)
            _dirtySlices[slice] = false;
        else
            needToUpdate = true;
    }

    private void ApplyMeshData()
    {
        // Combine slices into original buffers (kept names) for Unity Mesh API.
        ClearCombinedMeshDataOnly();

        int vertexBase = 0;

        for (int s = 0; s < SLICE_COUNT; s++)
        {
            SliceMeshData sd = _sliceData[s];
            if (sd.vertices == null || sd.vertices.Count == 0) continue;

            _vertices.AddRange(sd.vertices);
            _uvs.AddRange(sd.uvs);
            _uv2.AddRange(sd.uv2);
            _uv3.AddRange(sd.uv3);
            colors.AddRange(sd.colors);

            // triangles with offset
            for (int i = 0; i < sd.triangles.Count; i++)
                _triangles.Add(sd.triangles[i] + vertexBase);

            vertexBase += sd.vertices.Count;
        }

        Mesh mesh = null;

        if (_meshFilter != null)
        {
            mesh = _meshFilter.sharedMesh;
        }

        if (mesh == null)
        {
            mesh = new Mesh();
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            if (_meshFilter != null)
                _meshFilter.sharedMesh = mesh;
        }
        else
        {
            mesh.Clear(false);
        }

        mesh.SetVertices(_vertices);
        mesh.SetTriangles(_triangles, 0);
        mesh.SetUVs(0, _uvs);
        mesh.SetUVs(1, _uv2);
        mesh.SetUVs(2, _uv3);
        mesh.SetColors(colors);

        // Keep as in original; can be optimized later with cached normals if needed.
        mesh.RecalculateNormals();

    }

    private void ClearCombinedMeshDataOnly()
    {
        _vertices.Clear();
        _triangles.Clear();
        _uvs.Clear();
        _uv2.Clear();
        _uv3.Clear();
        colors.Clear();
    }

    private void ClearMeshData()
    {
        // kept name; now clears ALL slice buffers and marks all dirty (full rebuild)
        ClearCombinedMeshDataOnly();

        for (int i = 0; i < SLICE_COUNT; i++)
        {
            _sliceData[i].Clear();
            SetSliceDirty(i);
        }
    }

    bool CheckVoxel(Vector3 pos, bool isCurrentVoxelTransparent)
    {
        int x = Mathf.FloorToInt(pos.x);
        int y = Mathf.FloorToInt(pos.y);
        int z = Mathf.FloorToInt(pos.z);

        BlockCategory blockCategory;

        if (!IsVoxelInChunk(x, y, z))
        {
            byte blockId = _world.GetVoxelID(pos + Position);
            blockCategory = GetBlockType(blockId).Category;
        }
        else
        {
            blockCategory = GetBlockType(VoxelUtils.GetBlockID(VoxelMap[x, y, z])).Category;
        }

        return !((blockCategory == BlockCategory.Solid) && !isCurrentVoxelTransparent);
    }

    private void UpdateMeshData(Vector3 pos)
    {
        // Route all mesh writes to active slice buffer.
        // Safety: if called unexpectedly without active slice, do nothing.
        if (_activeSlice == null) return;

        ushort block = VoxelMap[(int)pos.x, (int)pos.y, (int)pos.z];
        byte blockId = VoxelUtils.GetBlockID(block);
        byte blockState = VoxelUtils.GetBlockState(block);
        bool isTransparent = false; // kept as in original (it was always false here)

        BlockType blockType = GetBlockType(blockId);

        bool isSlab = blockType.Category == BlockCategory.Slab;
        bool isDoor = blockType.Category == BlockCategory.Door;
        bool isGrass = blockType.Category == BlockCategory.Plant;
        Vector3[] verts = blockType.Verts[0];

        if (isSlab)
        {
            // original had unused random index; keep deterministic by state
            verts = blockType.Verts[blockState];
        }
        if (isDoor)
        {
            bool isOpened = blockState >= 8;
            int add = isOpened ? 1 : 0;

            verts = blockType.Verts[(blockState + add) % 4];
        }

        if (isGrass)
        {
            Vector3 center = pos + new Vector3(0.5f, 0f, 0.5f);
            float size = 1f;
            float height = 1f;
            float half = size / 2;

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

            AddGrassQuad(plane1, blockId, blockState);
            AddGrassQuad(plane2, blockId, blockState);
            return;
        }

        for (int p = 0; p < 6; p++)
        {

            TryAddFace(
                pos,
                verts,
                p,
                blockType,
                blockId,
                blockState,
                isTransparent
            );


        }
    }

    public void MarkSliceDirtyFromWorldY(int worldY)
    {
        MarkSliceDirty(worldY);
    }


    private void TryAddFace(
        Vector3 pos,
        Vector3[] verts,
        int faceIndex,
        BlockType blockType,
        byte blockId,
        byte blockState,
        bool isTransparent
    )
    {
        Vector3 neighborPos = pos + VoxelData.FaceChecks[faceIndex];

        bool renderFace = CheckVoxel(neighborPos, isTransparent);

        if (blockType.Category != BlockCategory.Solid)
            renderFace = true;

        if (!renderFace)
            return;

        // ================= Vertices =================
        Vector3 v0 = pos + verts[VoxelData.VoxelTris[faceIndex, 0]];
        Vector3 v1 = pos + verts[VoxelData.VoxelTris[faceIndex, 1]];
        Vector3 v2 = pos + verts[VoxelData.VoxelTris[faceIndex, 2]];
        Vector3 v3 = pos + verts[VoxelData.VoxelTris[faceIndex, 3]];

        _activeSlice.EnsureBuffers();
        _activeSlice.vertices.Add(v0);
        _activeSlice.vertices.Add(v1);
        _activeSlice.vertices.Add(v2);
        _activeSlice.vertices.Add(v3);

        AddTextureFromVerts(
            GetVoxelTexture(blockId, blockState, faceIndex),
            GetVoxelTint(blockId, blockState, faceIndex),
            GetVoxelOverlayTexture(blockId, blockState, faceIndex),
            GetVoxelOverlayTint(blockId, blockState, faceIndex),
            BlockPlacementState.UvQuarterTurns(blockType, blockState, faceIndex));

        // ================= Colors / AO =================
        float lightLevel = 0f;

        if (blockType.Category == BlockCategory.Solid)
        {
            Vector3 faceN = VoxelData.FaceChecks[faceIndex];
            Vector3Int basePos = new(
                (int)pos.x,
                (int)pos.y,
                (int)pos.z
            );

            float ao0 = ComputeAO(basePos, faceN, v0);
            float ao1 = ComputeAO(basePos, faceN, v1);
            float ao2 = ComputeAO(basePos, faceN, v2);
            float ao3 = ComputeAO(basePos, faceN, v3);
            _activeSlice.colors.Add(new Color(ao0, ao0, ao0, lightLevel));
            _activeSlice.colors.Add(new Color(ao1, ao1, ao1, lightLevel));
            _activeSlice.colors.Add(new Color(ao2, ao2, ao2, lightLevel));
            _activeSlice.colors.Add(new Color(ao3, ao3, ao3, lightLevel));
        }
        else
        {
            for (int i = 0; i < 4; i++)
                _activeSlice.colors.Add(new Color(1f, 1f, 1f, lightLevel));
        }

        // ================= Triangles =================
        int vi = _activeSlice.vertexIndex;

        _activeSlice.triangles.Add(vi);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 3);

        _activeSlice.vertexIndex += 4;

        // ================= Inner face (transparent) =================
        if (isTransparent && CheckVoxel(neighborPos, false))
        {
            _activeSlice.vertices.Add(v0);
            _activeSlice.vertices.Add(v1);
            _activeSlice.vertices.Add(v2);
            _activeSlice.vertices.Add(v3);

            AddTextureFromVerts(
                GetVoxelTexture(blockId, blockState, faceIndex),
                GetVoxelTint(blockId, blockState, faceIndex),
                GetVoxelOverlayTexture(blockId, blockState, faceIndex),
                GetVoxelOverlayTint(blockId, blockState, faceIndex),
                BlockPlacementState.UvQuarterTurns(blockType, blockState, faceIndex));

            for (int i = 0; i < 4; i++)
                _activeSlice.colors.Add(new Color(1f, 1f, 1f, lightLevel));

            vi = _activeSlice.vertexIndex;

            _activeSlice.triangles.Add(vi + 2);
            _activeSlice.triangles.Add(vi + 1);
            _activeSlice.triangles.Add(vi);
            _activeSlice.triangles.Add(vi + 3);
            _activeSlice.triangles.Add(vi + 1);
            _activeSlice.triangles.Add(vi + 2);

            _activeSlice.vertexIndex += 4;
        }
    }


    private void AddGrassQuad(Vector3[] quadVerts, byte blockId, byte blockState)
    {
        if (_activeSlice == null) return;
        _activeSlice.EnsureBuffers();

        _activeSlice.vertices.Add(quadVerts[0]);
        _activeSlice.vertices.Add(quadVerts[1]);
        _activeSlice.vertices.Add(quadVerts[2]);
        _activeSlice.vertices.Add(quadVerts[3]);

        AddTextureFromVerts(GetVoxelTexture(blockId, blockState, 0), GetVoxelTint(blockId, blockState, 0));

        float lightLevel = 0f;
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));

        int vi = _activeSlice.vertexIndex;

        _activeSlice.triangles.Add(vi);
        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 3);

        _activeSlice.vertexIndex += 4;

        // Back
        _activeSlice.vertices.Add(quadVerts[0]);
        _activeSlice.vertices.Add(quadVerts[1]);
        _activeSlice.vertices.Add(quadVerts[2]);
        _activeSlice.vertices.Add(quadVerts[3]);

        AddTextureFromVerts(GetVoxelTexture(blockId, blockState, 0), GetVoxelTint(blockId, blockState, 0));

        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));
        _activeSlice.colors.Add(new Color(1, 1, 1, lightLevel));

        vi = _activeSlice.vertexIndex;

        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 0);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 2);
        _activeSlice.triangles.Add(vi + 1);
        _activeSlice.triangles.Add(vi + 3);

        _activeSlice.vertexIndex += 4;
    }

    private void AddTexture(int textureId, bool isHalfHeight)
    {
        // kept method name for compatibility; now writes to active slice
        if (_activeSlice == null) return;

        float tilesPerRow = VoxelData.TextureAtlasSizeInBlocks / 2f;
        float yIndex = Mathf.Floor(textureId / tilesPerRow) * 2;
        float xIndex = (textureId % tilesPerRow) * 2;

        float x = xIndex * VoxelData.NormalizedBlockTextureSize;
        float y = yIndex * VoxelData.NormalizedBlockTextureSize;
        y = 1f - y - VoxelData.NormalizedBlockTextureSize;

        float size = VoxelData.NormalizedBlockTextureSize;
        float half = isHalfHeight ? size / 2f : size;

        _activeSlice.uvs.Add(new Vector2(x, y));
        _activeSlice.uvs.Add(new Vector2(x, y + half));
        _activeSlice.uvs.Add(new Vector2(x + size, y));
        _activeSlice.uvs.Add(new Vector2(x + size, y + half));
    }

    static readonly Vector2[] QUAD_UV =
    {
        new Vector2(0, 0),
        new Vector2(0, 1),
        new Vector2(1, 0),
        new Vector2(1, 1)
    };

    private void AddTextureFromVerts(int textureId, byte tintMode = 0, int overlayTextureId = -1,
        byte overlayTintMode = 0, int uvQuarterTurns = 0)
    {
        if (_activeSlice == null) return;

        // UV0: simple quad
        int turns = ((uvQuarterTurns % 4) + 4) % 4;
        for (int corner = 0; corner < 4; corner++)
        {
            int source = corner;
            for (int turn = 0; turn < turns; turn++)
                source = source == 0 ? 2 : source == 1 ? 0 : source == 2 ? 3 : 1;
            _activeSlice.uvs.Add(QUAD_UV[source]);
        }

        // UV1: texture array layer packed into x of uv2
        _activeSlice.uv2.Add(new Vector2(textureId, tintMode));
        _activeSlice.uv2.Add(new Vector2(textureId, tintMode));
        float encodedOverlay = overlayTextureId + 1;
        _activeSlice.uv3.Add(new Vector2(encodedOverlay, overlayTintMode));
        _activeSlice.uv3.Add(new Vector2(encodedOverlay, overlayTintMode));
        _activeSlice.uv3.Add(new Vector2(encodedOverlay, overlayTintMode));
        _activeSlice.uv3.Add(new Vector2(encodedOverlay, overlayTintMode));
        _activeSlice.uv2.Add(new Vector2(textureId, tintMode));
        _activeSlice.uv2.Add(new Vector2(textureId, tintMode));
    }

    private int GetVoxelTexture(byte blockId, byte blockState, int face)
    {
        BlockType blockType = GetBlockType(blockId);
        return blockType.GetTextureId(blockType, blockState, face);
    }

    #endregion

    #region Getters/Setters

    public ushort GetVoxel(Vector3 pos)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int yCheck = Mathf.FloorToInt(pos.y);
        int zCheck = Mathf.FloorToInt(pos.z);
        xCheck -= Mathf.FloorToInt(_chunkObject.transform.position.x);
        zCheck -= Mathf.FloorToInt(_chunkObject.transform.position.z);

        return VoxelMap[xCheck, yCheck, zCheck];
    }

    public byte GetVoxelID(Vector3 pos)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int yCheck = Mathf.FloorToInt(pos.y);
        int zCheck = Mathf.FloorToInt(pos.z);

        xCheck -= Mathf.FloorToInt(_chunkObject.transform.position.x);
        zCheck -= Mathf.FloorToInt(_chunkObject.transform.position.z);

        ushort voxel = VoxelMap[xCheck, yCheck, zCheck];
        byte blockId = VoxelUtils.GetBlockID(voxel);

        return blockId;
    }

    public byte GetVoxelState(Vector3 pos)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int yCheck = Mathf.FloorToInt(pos.y);
        int zCheck = Mathf.FloorToInt(pos.z);
        xCheck -= Mathf.FloorToInt(_chunkObject.transform.position.x);
        zCheck -= Mathf.FloorToInt(_chunkObject.transform.position.z);
        ushort voxel = VoxelMap[xCheck, yCheck, zCheck];
        byte blockState = VoxelUtils.GetBlockState(voxel);
        return blockState;
    }

    public void EditVoxelDefault(Vector3 pos, Items block)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int yCheck = Mathf.FloorToInt(pos.y);
        int zCheck = Mathf.FloorToInt(pos.z);

        int localX = xCheck - Mathf.FloorToInt(_chunkObject.transform.position.x);
        int localZ = zCheck - Mathf.FloorToInt(_chunkObject.transform.position.z);

        byte current = (byte)VoxelUtils.GetBlockID(VoxelMap[localX, yCheck, localZ]);
        if (current == (byte)block)
            return;

        VoxelMap[localX, yCheck, localZ] = (byte)block;
        IsSaveDirty = true;

        // Mark dirty slice(s) for partial rebuild
        MarkSliceDirty(yCheck);

        UpdateSurroundingVoxels(localX, yCheck, localZ);
        UpdateChunk();
    }

    public void EditVoxelWithState(Vector3 pos, Items block, byte state, bool isSourceClient = true)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int yCheck = Mathf.FloorToInt(pos.y);
        int zCheck = Mathf.FloorToInt(pos.z);

        int localX = xCheck - Mathf.FloorToInt(_chunkObject.transform.position.x);
        int localZ = zCheck - Mathf.FloorToInt(_chunkObject.transform.position.z);

        ushort prevValue = VoxelMap[localX, yCheck, localZ];
        ushort newValue = VoxelUtils.ComposeVoxel((byte)block, state);

        if (prevValue == newValue)
            return;

        VoxelMap[localX, yCheck, localZ] = newValue;
        IsSaveDirty = true;

        MarkSliceDirty(yCheck);

        UpdateSurroundingVoxels(localX, yCheck, localZ);

        if (isSourceClient)
            UpdateChunk();
        else
            UpdateChunk(lazyMode: true);
    }

    private byte GetVoxelTint(byte blockId, byte blockState, int face)
    {
        BlockType blockType = GetBlockType(blockId);
        int set = Mathf.Min(blockState / 4, blockType.FaceTints.Length - 1);
        return blockType.FaceTints[set][face];
    }

    private int GetVoxelOverlayTexture(byte blockId, byte blockState, int face)
    {
        BlockType blockType = GetBlockType(blockId);
        int set = Mathf.Min(blockState / 4, blockType.FaceOverlayTextures.Length - 1);
        return blockType.FaceOverlayTextures[set][face];
    }

    private byte GetVoxelOverlayTint(byte blockId, byte blockState, int face)
    {
        BlockType blockType = GetBlockType(blockId);
        int set = Mathf.Min(blockState / 4, blockType.FaceOverlayTints.Length - 1);
        return blockType.FaceOverlayTints[set][face];
    }

    public void LoadNetworkVoxelMap(ushort[] voxels)
    {
        int expected = VoxelData.ChunkWidth * VoxelData.ChunkHeight * VoxelData.ChunkWidth;
        if (voxels == null || voxels.Length != expected)
            throw new ArgumentException("Invalid full chunk snapshot", nameof(voxels));

        int index = 0;
        for (int y = 0; y < VoxelData.ChunkHeight; y++)
        for (int x = 0; x < VoxelData.ChunkWidth; x++)
        for (int z = 0; z < VoxelData.ChunkWidth; z++)
            VoxelMap[x, y, z] = voxels[index++];

        IsVoxelMapPopulated = true;
        ClearMeshData();
    }

    private BlockType GetBlockType(byte block)
    {
        if (blockTypes.TryGetValue(block, out BlockType blockType))
        {
            return blockType;
        }
        if (BlockRegistry.Types.TryGetValue((Items)block, out blockType))
        {
            blockTypes[block] = blockType;
            return blockType;
        }
        Debug.LogError($"[Chunk {Coord.x},{Coord.z}] Неизвестный блок с ID {block}");
        return null;
    }

    #endregion

    #region Save/Load

    public static bool TryDecodeSavedVoxelMap(string savedData, out ushort[] voxels)
    {
        voxels = null;
        if (string.IsNullOrEmpty(savedData) || !savedData.StartsWith("AAv3:")) return false;
        try
        {
            string base64 = LZString.DecompressFromBase64(savedData.Substring(5));
            if (string.IsNullOrEmpty(base64)) return false;
            ushort[] decoded = DecompressToUShortArray(Convert.FromBase64String(base64));
            if (decoded == null || decoded.Length !=
                VoxelData.ChunkWidth * VoxelData.ChunkHeight * VoxelData.ChunkWidth) return false;
            voxels = decoded;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void LoadChunkData()
    {
        if (_isLoaded) return;

        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
        string key = "Chunk" + Coord.x + "_" + Coord.z;
        string savedData = ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(key));

        if (savedData.StartsWith("AAv3:"))
        {
            string base64Data = LZString.DecompressFromBase64(savedData.Substring(5));
            if (string.IsNullOrEmpty(base64Data))
            {
                Debug.LogError("Ошибка: LZString не смог распаковать данные.");
                return;
            }

            byte[] compressedData = Convert.FromBase64String(base64Data);
            ushort[] decompressed = DecompressToUShortArray(compressedData);

            if (decompressed != null)
            {
                LoadFullChunk(decompressed);
            }
        }

        stopwatch.Stop();

        _isLoaded = true;
        IsSaveDirty = false;
        IsVoxelMapPopulated = true;
        needToUpdate = true;

        // after load, full rebuild required
        ClearMeshData();
    }

    public void LoadGlobalSave()
    {
        if (_isLoaded) return;

        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
        string key = "Chunk" + Coord.x + "_" + Coord.z;

        if (!World.Instance.globalWorldSave.TryGetValue(key, out string savedData))
        {
            Debug.LogWarning($"[Chunk {Coord.x},{Coord.z}] Нет данных в globalSave для ключа {key}");
            return;
        }

        string base64Data = LZString.DecompressFromBase64(savedData.Substring(5));
        if (string.IsNullOrEmpty(base64Data))
        {
            Debug.LogError("Ошибка: LZString не смог распаковать данные из globalSave.");
            return;
        }

        byte[] compressedData = Convert.FromBase64String(base64Data);
        ushort[] decompressed;
        if (savedData.StartsWith("AAv2:"))
        {
            decompressed = DecompressByteArray(compressedData);
        }
        else if (savedData.StartsWith("AAv3:"))
        {
            decompressed = DecompressToUShortArray(compressedData);
        }
        else
        {
            Debug.LogError($"Неизвестный формат данных в globalSave для ключа {key}");
            return;
        }
        if (decompressed != null)
        {
            LoadFullChunk(decompressed);
        }

        stopwatch.Stop();

        _isLoaded = true;
        IsSaveDirty = false;
        IsVoxelMapPopulated = true;
        needToUpdate = true;

        // after load, full rebuild required
        ClearMeshData();
    }

    private void LoadFullChunk(ushort[] flatData)
    {
        int expectedSize = VoxelData.ChunkWidth * VoxelData.ChunkHeight * VoxelData.ChunkWidth;

        if (flatData == null || flatData.Length != expectedSize)
        {
            Debug.LogError($"Ошибка загрузки чанка: неверный размер данных. Ожидалось {expectedSize}, получено {flatData?.Length}");
            return;
        }

        int index = 0;
        for (int y = 0; y < VoxelData.ChunkHeight; y++)
        {
            for (int x = 0; x < VoxelData.ChunkWidth; x++)
            {
                for (int z = 0; z < VoxelData.ChunkWidth; z++)
                {
                    VoxelMap[x, y, z] = flatData[index++];
                }
            }
        }
    }

    private static ushort[] DecompressToUShortArray(byte[] compressed)
    {
        if (compressed == null || compressed.Length == 0)
        {
            Debug.LogError("Ошибка: массив для распаковки пуст.");
            return null;
        }

        byte mode = compressed[0];
        byte[] dataPortion = compressed.Skip(1).ToArray();

        if (mode != 0)
        {
            Debug.LogError($"Неизвестный режим упаковки: {mode}");
            return null;
        }

        List<ushort> unpacked = new List<ushort>();
        for (int i = 0; i < dataPortion.Length; i += 2)
        {
            if (i + 1 >= dataPortion.Length)
            {
                Debug.LogError("Ошибка распаковки: некорректная длина байтов.");
                return null;
            }

            ushort value = (ushort)(dataPortion[i] | (dataPortion[i + 1] << 8));
            unpacked.Add(value);
        }

        List<ushort> result = new List<ushort>();
        for (int i = 0; i < unpacked.Count; i += 2)
        {
            ushort count = unpacked[i];
            ushort value = unpacked[i + 1];

            for (int j = 0; j < count; j++)
            {
                result.Add(value);
            }
        }

        return result.ToArray();
    }

    private ushort[] DecompressByteArray(byte[] compressed)
    {
        if (compressed == null || compressed.Length == 0)
        {
            Debug.LogError("Ошибка: массив для распаковки пуст.");
            return null;
        }

        byte mode = compressed[0];
        byte[] dataPortion = compressed.Skip(1).ToArray();

        List<byte> unpacked = new List<byte>();

        if (mode == 1)
        {
            foreach (byte packed in dataPortion)
            {
                byte count = (byte)(packed >> 4);
                byte value = (byte)(packed & 0b1111);
                unpacked.Add(count);
                unpacked.Add(value);
            }
        }
        else if (mode == 0)
        {
            unpacked.AddRange(dataPortion);
        }
        else
        {
            Debug.LogError($"Неизвестный режим упаковки: {mode}");
            return null;
        }

        List<ushort> data = new List<ushort>();

        for (int i = 0; i < unpacked.Count; i += 2)
        {
            if (i + 1 >= unpacked.Count)
            {
                Debug.LogError("Ошибка RLE: недостаточно данных для пары count-value.");
                break;
            }

            byte count = unpacked[i];
            byte value = unpacked[i + 1];

            for (int j = 0; j < count; j++)
            {
                data.Add((ushort)(value & 0xFF));
            }
        }

        return data.ToArray();
    }

    private static ushort[] FlattenVoxelMap(ushort[,,] voxelMap)
    {
        int size =
            VoxelData.ChunkWidth *
            VoxelData.ChunkHeight *
            VoxelData.ChunkWidth;

        ushort[] data = new ushort[size];
        int index = 0;

        for (int y = 0; y < VoxelData.ChunkHeight; y++)
            for (int x = 0; x < VoxelData.ChunkWidth; x++)
                for (int z = 0; z < VoxelData.ChunkWidth; z++)
                    data[index++] = voxelMap[x, y, z];

        return data;
    }

    private static byte[] CompressToUShortRLE(ushort[] data)
    {
        List<byte> result = new List<byte>();

        result.Add(0);

        int i = 0;
        while (i < data.Length)
        {
            ushort value = data[i];
            ushort count = 1;

            while (i + count < data.Length &&
                   data[i + count] == value &&
                   count < ushort.MaxValue)
            {
                count++;
            }

            result.Add((byte)(count & 0xFF));
            result.Add((byte)(count >> 8));

            result.Add((byte)(value & 0xFF));
            result.Add((byte)(value >> 8));

            i += count;
        }

        return result.ToArray();
    }

    public void SaveChunkData()
    {
        SaveVoxelMapToPlayerPrefs(Coord.x, Coord.z, VoxelMap);
        IsSaveDirty = false;
    }

    public static void SaveVoxelMapToPlayerPrefs(int chunkX, int chunkZ, ushort[,,] voxelMap)
    {
        string key = "Chunk" + chunkX + "_" + chunkZ;

        ClientCloudPlayerPrefs.SetString(LocalGameSaveKeys.For(key), EncodeSavedVoxelMap(voxelMap));
    }

    public static string EncodeSavedVoxelMap(ushort[,,] voxelMap)
    {

        ushort[] flat = FlattenVoxelMap(voxelMap);
        byte[] compressed = CompressToUShortRLE(flat);

        string base64 = Convert.ToBase64String(compressed);
        return "AAv3:" + LZString.CompressToBase64(base64);
    }

    public void ReloadChunkDataFromPlayerPrefs()
    {
        _isLoaded = false;
        LoadChunkData();
    }

    public void ResetForOfflineRegeneration()
    {
        _isLoaded = false;
        IsSaveDirty = false;
        IsVoxelMapPopulated = false;
        needToUpdate = false;
        Modifications.Clear();
        ClearMeshData();
    }

    #endregion
}

public static class VoxelUtils
{
    public static byte GetBlockID(ushort voxel) => (byte)(voxel & 0xFF);
    public static byte GetBlockState(ushort voxel) => (byte)((voxel >> 8) & 0xFF);

    public static ushort ComposeVoxel(byte blockType, byte blockState) =>
        (ushort)((blockState << 8) | blockType);
}

[Serializable]
public class ChunkDataArrayWrapper
{
    public ushort[] VoxelMap;

    public ChunkDataArrayWrapper(ushort[] VoxelMap)
    {
        this.VoxelMap = VoxelMap;
    }
}

[Serializable]
public class ChunkUshortWrapper
{
    public ushort[] VoxelMap;

    public ChunkUshortWrapper(ushort[] VoxelMap)
    {
        this.VoxelMap = VoxelMap;
    }
}

[Serializable]
public class ChunkIntWrapper
{
    public int[] VoxelMap;

    public ChunkIntWrapper(int[] VoxelMap)
    {
        this.VoxelMap = VoxelMap;
    }
}
