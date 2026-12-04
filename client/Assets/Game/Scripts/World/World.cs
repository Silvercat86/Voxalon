using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
//using PlayerPrefs = RedefineYG.PlayerPrefs;

public class World : MonoBehaviour, IVoxelSelectionSource
{
    public event System.Action<ChunkPosition> ChunkRequested;
    public event System.Action<ChunkPosition> ChunkLoaded;
    public event System.Action<ChunkPosition> ChunkInvalidated;
    public event System.Action<ChunkPosition> ChunkUnloaded;
    public static World Instance;


    [Range(0.7f, -1)]
    public float globalLightLevel;
    public Color day;
    public Color night;
    public int Seed;
    public bool IsOnlineWorld { get; private set; }
    private bool hasStarted;
    private bool runtimeInitialized;
    private bool loadedOfflinePlayerPosition;
    private bool offlinePregenerationRunning;
    private const string OfflineWorldSeedKey = "OfflineWorldSeed";
    private Vector3 offlineSafeSpawn = VoxelData.OfflineDefaultSpawnPosition;
    private IChunkSource chunkSource;
    private ILocalVoxelGenerator localVoxelGenerator;
    private bool persistLocalChunks = true;
    private bool hasConfiguredLocalSpawn;

    public void ConfigureLocalGenerator(ILocalVoxelGenerator generator)
    {
        if (IsOnlineWorld || runtimeInitialized || hasStarted)
            throw new System.InvalidOperationException("Local generation must be configured before an offline world starts");
        localVoxelGenerator = generator;
    }
    public void ConfigureLocalChunkPersistence(bool enabled)
    {
        if (IsOnlineWorld || runtimeInitialized || hasStarted)
            throw new System.InvalidOperationException("Local chunk persistence must be configured before an offline world starts");
        persistLocalChunks = enabled;
    }
    public void ConfigureLocalSpawn(Vector3 position)
    {
        if (IsOnlineWorld || runtimeInitialized || hasStarted)
            throw new System.InvalidOperationException("Local spawn must be configured before an offline world starts");
        offlineSafeSpawn = position;
        hasConfiguredLocalSpawn = true;
    }
    public void UpdateLocalSpawn(Vector3 position)
    {
        if (IsOnlineWorld || !hasConfiguredLocalSpawn)
            throw new System.InvalidOperationException("Only a configured local world can update its spawn");
        offlineSafeSpawn = position;
    }
    private Inventory inventory;
    private int viewDistanceInChunks = 5;
    private bool viewDistanceDirty;

    public int ViewDistanceInChunks => viewDistanceInChunks;
    public Vector3 OfflineSafeSpawnPosition => offlineSafeSpawn;

    public int biomeSize = 1;


    public Transform Player;


    public Material Material;




    public GameObject DirtBlock;

    public GameObject BlockParticles;




    private Chunk[,] _chunks = new Chunk[VoxelData.WorldSizeInChunks, VoxelData.WorldSizeInChunks];

    private readonly WaitForSeconds waitHalfSecond = new WaitForSeconds(0.5f);
    private readonly WaitForSeconds waitSecond = new WaitForSeconds(1f);
    private readonly WaitForSeconds wait100ms = new WaitForSeconds(0.1f);
    private readonly WaitForSeconds wait050ms = new WaitForSeconds(0.05f);
    private readonly WaitForSeconds wait10ms = new WaitForSeconds(0.01f);


    public List<MineGenerator> mineGenerators = new List<MineGenerator>();

    public bool IsPositionInMine(Vector3 pos)
    {
        foreach (var mg in mineGenerators)
        {
            if (mg.IsPositionInsideMine(pos))
            {
                return true;
            }
        }
        return false;
    }



    private List<ChunkCoord> _activeChunks = new List<ChunkCoord>();
    private ChunkCoord _playerLastChunkCoord;
    private Queue<VoxelMod> _modifications = new Queue<VoxelMod>();







    public Dictionary<string, string> globalWorldSave = new Dictionary<string, string> {};


    private RuntimeBiome[] biomes;
    private RuntimeBiome[] specialBiomes;
    private float configuredAmbientOcclusionStrength = float.NaN;
    private Material runtimeMaterial;
    private Dictionary<RuntimeBiome, List<FastNoiseLite>> biomeNoiseOctaves = new();


    int[,] biomeMap = new int[VoxelData.WorldSizeInChunks, VoxelData.WorldSizeInChunks];


    private Queue<Chunk> chunksToGenerate = new Queue<Chunk>();
    private readonly Queue<ChunkCoord> chunksToUnload = new Queue<ChunkCoord>();
    private readonly HashSet<long> queuedForUnload = new HashSet<long>();

    [Header("Chunk frame budgets")]
    [SerializeField, Min(0.25f)] private float chunkLoadBudgetMilliseconds = 2f;
    [SerializeField, Min(0.25f)] private float chunkMeshBudgetMilliseconds = 3f;
    [SerializeField, Min(0.25f)] private float chunkWorkBudgetMilliseconds = 4f;
    [SerializeField, Range(1, 16)] private int maximumChunkUnloadsPerFrame = 2;
    private int chunkWorkBudgetFrame = -1;
    private double chunkWorkDeadline;

    internal double BeginChunkWorkFrame()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (chunkWorkBudgetFrame != Time.frameCount)
        {
            chunkWorkBudgetFrame = Time.frameCount;
            chunkWorkDeadline = now + chunkWorkBudgetMilliseconds / 1000d;
        }
        return now;
    }

    private bool ShouldYieldChunkWork(double stageStart, float stageBudgetMilliseconds)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        return now >= chunkWorkDeadline || (now - stageStart) * 1000d >= stageBudgetMilliseconds;
    }

    internal bool ShouldYieldChunkMeshWork(double stageStart) =>
        ShouldYieldChunkWork(stageStart, chunkMeshBudgetMilliseconds);

    private bool ShouldYieldChunkLoadWork(double stageStart) =>
        ShouldYieldChunkWork(stageStart, chunkLoadBudgetMilliseconds);

    internal bool IsCurrentChunk(Chunk chunk)
    {
        int x = chunk.Coord.x;
        int z = chunk.Coord.z;
        return IsChunkInWorld(x, z) && ReferenceEquals(_chunks[x, z], chunk);
    }


    public void RebuildAllChunks()
    {
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        {
            for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
            {
                Chunk ch = _chunks[x, z];
                if (ch != null)
                {
                    ch.MarkAllSlicesDirty();
                    ch.needToUpdate = true;
                }
            }
        }
    }

    public void ApplyAmbientOcclusion(bool enabled)
    {
        if (!runtimeInitialized || Material == null || !Material.HasProperty("_AO")) return;
        if (float.IsNaN(configuredAmbientOcclusionStrength))
            configuredAmbientOcclusionStrength = Material.GetFloat("_AO");
        Material.SetFloat("_AO", enabled ? configuredAmbientOcclusionStrength : 0f);
    }

    public void RebuildMissingAmbientOcclusion()
    {
        foreach (ChunkCoord coord in _activeChunks)
        {
            Chunk chunk = _chunks[coord.x, coord.z];
            if (chunk != null && chunk.MarkSlicesWithoutAmbientOcclusionDirty())
                chunk.needToUpdate = true;
        }
    }




    public int viewmodiferforSDistance = 3;






    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }

        if (!TryGetComponent(out WorldPregenerator _))
            gameObject.AddComponent<WorldPregenerator>();
        if (!TryGetComponent(out AdminChunkExporter _))
            gameObject.AddComponent<AdminChunkExporter>();
    }
    private void Start()
    {
        if (!runtimeInitialized)
            throw new System.InvalidOperationException("World requires GameBootstrap initialization before Start");
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }

    public void InitializeRuntime(IChunkSource source)
    {
        if (runtimeInitialized)
            return;
        runtimeInitialized = true;
        chunkSource = source;
        if (!IsOnlineWorld && ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(OfflineWorldSeedKey)))
            Seed = ClientCloudPlayerPrefs.GetInt(LocalGameSaveKeys.For(OfflineWorldSeedKey));
        hasStarted = true;
        Time.timeScale = 1f;
        CursorLockController.RequestGameplayLock();

        if (Material != null)
        {
            runtimeMaterial = new Material(Material) { name = Material.name + " (World Runtime)" };
            Material = runtimeMaterial;
        }

        Material.SetTexture(
        "_BlockTex",
        BlockTextureLibrary.Instance.TextureArray
    );

        viewmodiferforSDistance = ClientCloudPlayerPrefs.GetInt("viewmodiferforSDistance", 3);

        bool aoOn = ClientCloudPlayerPrefs.GetInt("gfx_ao_shadows", 1) != 0;


        Chunk.SetAmbientOcclusion(aoOn, rebuildAll: false);

        LoadPlayerData();


        if (!IsOnlineWorld)
            Random.InitState(Seed);

        StartCoroutine(WorldGenerationRoutine());

        if (!IsOnlineWorld)
            StartCoroutine(WorldSaver());





    }

    public void SetViewDistance(int radius)
    {
        int next = Mathf.Clamp(radius, ProductSettings.MinimumViewDistance, ProductSettings.MaximumViewDistance);
        if (viewDistanceInChunks == next)
            return;
        viewDistanceInChunks = next;
        viewDistanceDirty = true;
    }

    #region World Generation
    private IEnumerator WorldGenerationRoutine()
    {
        //yield return StartCoroutine(LoadWorldSave());
        // yield return null;
        yield return new WaitForSeconds(0.25f);
        if (!IsOnlineWorld)
        {
            ActualizeBiomNoises();
            GenerateBiomMap();
            if (!hasConfiguredLocalSpawn) StartCoroutine(ResolveOfflineSafeSpawnRoutine());
        }
        StartCoroutine(WorldUpdate());
        StartCoroutine(ChunkGeneratorLoop());
        StartCoroutine(ChunkUpdateLoop());
        StartCoroutine(ChunkUnloadLoop());
        if (!IsOnlineWorld)
            StartCoroutine(ApplyModifications());



    }
    private void ActualizeBiomNoises()
    {
        EnsureRuntimeBiomes();
        foreach (RuntimeBiome biome in biomes)
        {
            if (!biomeNoiseOctaves.ContainsKey(biome))
            {
                List<FastNoiseLite> noiseList = new List<FastNoiseLite>();
                foreach (RuntimeNoiseOctave octave in biome.NoiseOctaves)
                {
                    FastNoiseLite noise = new FastNoiseLite(Seed);
                    noise.SetNoiseType(octave.NoiseType);
                    noise.SetFrequency(octave.Frequency);
                    noiseList.Add(noise);
                }
                biomeNoiseOctaves[biome] = noiseList;
            }
        }

        foreach (RuntimeBiome biome in specialBiomes)
        {
            if (!biomeNoiseOctaves.ContainsKey(biome))
            {
                List<FastNoiseLite> noiseList = new List<FastNoiseLite>();
                foreach (RuntimeNoiseOctave octave in biome.NoiseOctaves)
                {
                    FastNoiseLite noise = new FastNoiseLite(Seed);
                    noise.SetNoiseType(octave.NoiseType);
                    noise.SetFrequency(octave.Frequency);
                    noiseList.Add(noise);
                }
                biomeNoiseOctaves[biome] = noiseList;
            }
        }

    }


    private void GenerateBiomMap()
    {
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        {
            for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
            {
                // Biomes are assigned procedurally on demand for every chunk.
                biomeMap[x, z] = -1;
            }
        }
    }


    private static Vector2Int CardinalFromForward(Vector3 forward)
    {
        // проекция на XZ
        Vector2 f = new Vector2(forward.x, forward.z);
        if (f.sqrMagnitude < 1e-6f) return new Vector2Int(1, 0); // дефолт: вправо

        if (Mathf.Abs(f.x) >= Mathf.Abs(f.y))
            return new Vector2Int(f.x >= 0 ? 1 : -1, 0); // по X
        else
            return new Vector2Int(0, f.y >= 0 ? 1 : -1); // по Z
    }


    



    private IEnumerable<Vector2Int> DiamondThenSquareOffsets(int radius, Vector3 forward)
    {
        Vector2 fwd2 = new Vector2(forward.x, forward.z).normalized;

        List<(Vector2Int off, int dist, float viewDot)> diamond = new();
        List<(Vector2Int off, int dist, float viewDot)> squareExtra = new();

        for (int x = -radius; x <= radius; x++)
        {
            for (int z = -radius; z <= radius; z++)
            {
                int manhattan = Mathf.Abs(x) + Mathf.Abs(z);
                int chebyshev = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));

                if (chebyshev > radius)
                    continue;

                Vector2 dir = new Vector2(x, z);
                float dot = dir.sqrMagnitude > 0
                    ? Vector2.Dot(dir.normalized, fwd2)
                    : 1f;

                var entry = (new Vector2Int(x, z), chebyshev, dot);

                if (manhattan <= radius)
                    diamond.Add(entry);       // ромб
                else
                    squareExtra.Add(entry);   // углы
            }
        }

        // 1️⃣ ромб: ближе → по взгляду
        diamond.Sort((a, b) =>
        {
            int d = a.dist.CompareTo(b.dist);
            if (d != 0) return d;
            return b.viewDot.CompareTo(a.viewDot);
        });

        // 2️⃣ углы: тоже ближе → по взгляду
        squareExtra.Sort((a, b) =>
        {
            int d = a.dist.CompareTo(b.dist);
            if (d != 0) return d;
            return b.viewDot.CompareTo(a.viewDot);
        });

        foreach (var e in diamond)
            yield return e.off;

        foreach (var e in squareExtra)
            yield return e.off;
    }




    #endregion






    #region Chunk Management




    private IEnumerator ChunkGeneratorLoop()
    {
        while (true)
        {
            if (offlinePregenerationRunning) { yield return null; continue; }
            double stageStart = BeginChunkWorkFrame();

            ChunkCoord center = GetChunkCoordFromVector3(Player.position);
            int R = viewDistanceInChunks;

            foreach (var off in DiamondThenSquareOffsets(R, Player.forward))

            {
                if (ShouldYieldChunkLoadWork(stageStart))
                    break;
                if (!GetChunkCoordFromVector3(Player.position).Equals(center))
                    break;


                int x = center.x + off.x;
                int z = center.z + off.y;

                if (!IsChunkInWorld(x, z))
                    continue;

                if (_chunks[x, z] == null)
                {
                    _chunks[x, z] = new Chunk(new ChunkCoord(x, z), this, true);
                    _activeChunks.Add(new ChunkCoord(x, z));
                    ChunkRequested?.Invoke(new ChunkPosition(x, z));
                }

                Chunk chunk = _chunks[x, z];

                if (chunk.IsVoxelMapPopulated)
                    continue;

                if (IsOnlineWorld)
                {
                    if (chunkSource != null)
                    {
                        if (chunkSource.TryTakeChunk(x, z, out ushort[] voxels))
                        {
                            chunk.LoadNetworkVoxelMap(voxels);
                            OnChunkVoxelMapReady(chunk);
                        }
                        else
                        {
                            chunkSource.RequestChunk(x, z);
                        }
                    }
                    ClientPerformanceDiagnostics.SetChunkQueues(
                        CountChunksAwaitingVoxelData(), CountChunksAwaitingMesh(), chunksToUnload.Count);
                    if (ShouldYieldChunkLoadWork(stageStart))
                        break;
                    continue;
                }

                string key = $"Chunk{chunk.Coord.x}_{chunk.Coord.z}";

                if (globalWorldSave.ContainsKey(key))
                {
                    Debug.Log($"Loading chunk from global save: {key}");
                    chunk.LoadGlobalSave();
                    chunk.IsVoxelMapPopulated = true;
                }
                else
                {
                    if (persistLocalChunks && ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key)))
                    {
                        Debug.Log($"Loading chunk from PlayerPrefs: {key}");
                        chunk.LoadChunkData();
                    }
                    else
                    {
                        yield return GenerateChunkMap(chunk);
                    }
                }

                if (!IsCurrentChunk(chunk) || !chunk.IsVoxelMapPopulated)
                    break;
                OnChunkVoxelMapReady(chunk);
                ClientPerformanceDiagnostics.SetChunkQueues(
                    CountChunksAwaitingVoxelData(), CountChunksAwaitingMesh(), chunksToUnload.Count);
                if (ShouldYieldChunkLoadWork(stageStart))
                    break;
            }

            yield return null;
        }
    }


    private IEnumerator ChunkUpdateLoop()
    {
        while (true)
        {
            if (offlinePregenerationRunning) { yield return null; continue; }
            double stageStart = BeginChunkWorkFrame();

            ChunkCoord center = GetChunkCoordFromVector3(Player.position);
            int R = viewDistanceInChunks;

            foreach (var off in DiamondThenSquareOffsets(R, Player.forward))

            {
                if (ShouldYieldChunkMeshWork(stageStart))
                    break;
                if (!GetChunkCoordFromVector3(Player.position).Equals(center))
                    break;



                int x = center.x + off.x;
                int z = center.z + off.y;

                if (!IsChunkInWorld(x, z))
                    continue;

                Chunk chunk = _chunks[x, z];
                if (chunk == null || !chunk.IsVoxelMapPopulated || !chunk.needToUpdate)
                    continue;

                chunk.needToUpdate = false;


                yield return chunk.UpdateChunkCoroutine();
                ClientPerformanceDiagnostics.SetChunkQueues(
                    CountChunksAwaitingVoxelData(), CountChunksAwaitingMesh(), chunksToUnload.Count);
                if (ShouldYieldChunkMeshWork(stageStart))
                    break;
            }

            yield return null;
        }
    }





    private IEnumerator GenerateChunkMap(Chunk chunk)
    {

        int myGen = generationId;

        ushort[,,] map = new ushort[
            VoxelData.ChunkWidth,
            VoxelData.ChunkHeight,
            VoxelData.ChunkWidth];

        Vector3 pos = chunk.Position;
        double stageStart = BeginChunkWorkFrame();

        for (int y = 0; y < VoxelData.ChunkHeight; y++)
        {
            if (myGen != generationId || !IsCurrentChunk(chunk))
                yield break;

            for (int x = 0; x < VoxelData.ChunkWidth; x++)
            {
                for (int z = 0; z < VoxelData.ChunkWidth; z++)
                {
                    map[x, y, z] = GenerateVoxel(new Vector3(x, y, z) + pos, chunk);
                }
                if (ShouldYieldChunkLoadWork(stageStart))
                {
                    yield return null;
                    stageStart = BeginChunkWorkFrame();
                }
            }
        }

        if (myGen != generationId || !IsCurrentChunk(chunk))
            yield break;
        if (localVoxelGenerator == null) ApplyUnderground(map, chunk);
        chunk.VoxelMap = map;
        chunk.IsVoxelMapPopulated = true;

    }



    private IEnumerator ApplyModifications()
    {
        while (true)
        {
            if (offlinePregenerationRunning) { yield return null; continue; }
            int count = 0;

            List<VoxelMod> mods = new List<VoxelMod>();

            while (_modifications.Count > 0)
            {
                VoxelMod v = _modifications.Dequeue();
                ChunkCoord c = GetChunkCoordFromVector3(v.Position);
                if (!IsChunkInWorld(c.x, c.z) || v.Position.y < 0 || v.Position.y > VoxelData.ChunkHeight)
                {
                    continue;
                }
                if (_chunks[c.x, c.z] != null)
                {


                    _chunks[c.x, c.z].Modifications.Enqueue(v);
                    _chunks[c.x, c.z].needToUpdate = true;


                }
                else
                {
                    
                    mods.Add(v);

                }



                count++;
                if (count > 200)
                {
                    count = 0;
                    yield return null;
                }
            }

            foreach (VoxelMod v in mods)
            {
                _modifications.Enqueue(v);
            }
            yield return new WaitForSeconds(1f);
        }


    }



    private void CheckViewDistance()
    {
        ChunkCoord current = GetChunkCoordFromVector3(Player.position);

        if (!viewDistanceDirty && current.Equals(_playerLastChunkCoord))
            return;

        generationId++;
        chunksToGenerate.Clear();

        _playerLastChunkCoord = current;
        viewDistanceDirty = false;

        int chunkX = current.x;
        int chunkZ = current.z;

        int R = viewDistanceInChunks;

        Vector2Int startDir = CardinalFromForward(Player.forward);

        List<ChunkCoord> previouslyActive = new(_activeChunks);
        Debug.Log($"Previously active chunks: {previouslyActive.Count}");
        _activeChunks.Clear();

        foreach (var off in DiamondThenSquareOffsets(R, Player.forward))

        {
            int x = chunkX + off.x;
            int z = chunkZ + off.y;

            if (!IsChunkInWorld(x, z))
                continue;

            ChunkCoord coord = new(x, z);

            if (_chunks[x, z] == null)
            {
                _chunks[x, z] = new Chunk(coord, this, true);
                chunksToGenerate.Enqueue(_chunks[x, z]);
                ChunkRequested?.Invoke(new ChunkPosition(x, z));
            }

            if (Chunk.AmbientOcclusionEnabled && _chunks[x, z].MarkSlicesWithoutAmbientOcclusionDirty())
                _chunks[x, z].needToUpdate = true;
            if (_chunks[x, z].IsVoxelMapPopulated && _chunks[x, z].HasDirtySlices)
                _chunks[x, z].needToUpdate = true;

            _activeChunks.Add(coord);

            previouslyActive.RemoveAll(c => c.x == x && c.z == z);

        }

        Debug.Log($"Currently active chunks: {_activeChunks.Count}");
        Debug.Log($"Chunks to unload: {previouslyActive.Count}");

        // Defer unload work so view-distance changes cannot destroy many meshes in one frame.
        foreach (var c in previouslyActive)
        {
            Chunk ch = _chunks[c.x, c.z];
            if (ch == null) continue;
            long key = ((long)c.x << 32) | (uint)c.z;
            if (queuedForUnload.Add(key))
                chunksToUnload.Enqueue(c);
        }
    }

    private void EnsureRuntimeBiomes()
    {
        if (biomes != null) return;
        biomes = WorldgenBiomeCatalog.Biomes;
        specialBiomes = WorldgenBiomeCatalog.SpecialBiomes;
    }

    public void ConfigureInventory(Inventory value)
    {
        inventory = value ?? throw new System.ArgumentNullException(nameof(value));
        if (!IsOnlineWorld)
            OfflineDropPersistence.Restore(this);
    }

    private IEnumerator ChunkUnloadLoop()
    {
        while (true)
        {
            if (offlinePregenerationRunning) { yield return null; continue; }
            int processed = 0;
            while (processed < maximumChunkUnloadsPerFrame && chunksToUnload.Count > 0)
            {
                ChunkCoord coord = chunksToUnload.Dequeue();
                long key = ((long)coord.x << 32) | (uint)coord.z;
                queuedForUnload.Remove(key);
                if (_activeChunks.Exists(active => active.Equals(coord)))
                    continue;

                Chunk chunk = _chunks[coord.x, coord.z];
                if (chunk == null)
                    continue;
                if (!IsOnlineWorld && persistLocalChunks && chunk.IsSaveDirty)
                {
                    chunk.SaveChunkData();
                    ClientCloudPlayerPrefs.Save();
                }
                chunkSource?.ForgetChunk(coord.x, coord.z);
                chunk.DisposeMeshes();
                if (chunk._chunkObject != null)
                    Destroy(chunk._chunkObject);
                _chunks[coord.x, coord.z] = null;
                MarkLoadedNeighborsForUpdate(coord.x, coord.z);
                ChunkUnloaded?.Invoke(new ChunkPosition(coord.x, coord.z));
                processed++;
            }

            ClientPerformanceDiagnostics.SetChunkQueues(
                CountChunksAwaitingVoxelData(), CountChunksAwaitingMesh(), chunksToUnload.Count);
            yield return null;
        }
    }

    private int CountChunksAwaitingVoxelData()
    {
        int count = 0;
        foreach (ChunkCoord coord in _activeChunks)
        {
            Chunk chunk = _chunks[coord.x, coord.z];
            if (chunk != null && !chunk.IsVoxelMapPopulated) count++;
        }
        return count;
    }

    private int CountChunksAwaitingMesh()
    {
        int count = 0;
        foreach (ChunkCoord coord in _activeChunks)
        {
            Chunk chunk = _chunks[coord.x, coord.z];
            if (chunk != null && chunk.IsVoxelMapPopulated && chunk.needToUpdate) count++;
        }
        return count;
    }



    private int generationId = 0;









    private IEnumerator WorldUpdate()
    {
        while (true)
        {
            yield return waitHalfSecond;

            CheckViewDistance();


        }
    }

    #endregion

    #region Supporting Methods
    public bool IsChunkInWorld(int x, int z)
    {
        if (x > 0 && x < VoxelData.WorldSizeInChunks - 1 && z > 0 && z < VoxelData.WorldSizeInChunks - 1)
        {
            return true;

        }
        return false;


    }

    public bool IsVoxelInWorld(Vector3 pos)
    {
        if (pos.x >= 0 && pos.x < VoxelData.WorldSizeInBlocks && pos.y >= 0 && pos.y < VoxelData.ChunkHeight && pos.z >= 0 && pos.z < VoxelData.WorldSizeInBlocks)
        {
            return true;
        }

        return false;
    }

    public bool CheckForVoxel(Vector3 pos)
    {

        ChunkCoord chunkCoord = new ChunkCoord(pos);
        if (!IsChunkInWorld(chunkCoord.x, chunkCoord.z) || pos.y < 0 || pos.y > VoxelData.ChunkHeight)
        {
            return false;
        }
        if (_chunks[chunkCoord.x, chunkCoord.z] != null && _chunks[chunkCoord.x, chunkCoord.z].IsVoxelMapPopulated)
        {
            return _chunks[chunkCoord.x, chunkCoord.z].GetVoxelID(pos) != 0;
        }



        return true;
    }


    public Chunk GetChunkFromVector3(Vector3 pos)
    {
        int x = Mathf.FloorToInt(pos.x / VoxelData.ChunkWidth);
        int z = Mathf.FloorToInt(pos.z / VoxelData.ChunkWidth);

        if (!IsChunkInWorld(x, z))
        {
            return null;
        }

        return _chunks[x, z];
    }

    public ChunkCoord GetChunkCoordFromVector3(Vector3 pos)
    {
        int x = Mathf.FloorToInt(pos.x / VoxelData.ChunkWidth);
        int z = Mathf.FloorToInt(pos.z / VoxelData.ChunkWidth);
        return new ChunkCoord(x, z);
    }

    public byte GetVoxelID(Vector3 pos)
    {
        ChunkCoord chunkCoord = new ChunkCoord(pos);

        if (!IsChunkInWorld(chunkCoord.x, chunkCoord.z) || pos.y < 0 || pos.y > VoxelData.ChunkHeight)
        {

            return 0;
        }
        if (_chunks[chunkCoord.x, chunkCoord.z] != null && _chunks[chunkCoord.x, chunkCoord.z].IsVoxelMapPopulated)
        {
            return _chunks[chunkCoord.x, chunkCoord.z].GetVoxelID(pos);
        }

        return 0;
    }

    public ushort GetVoxel(Vector3 pos)
    {
        ChunkCoord chunkCoord = new ChunkCoord(pos);
        if (!IsChunkInWorld(chunkCoord.x, chunkCoord.z) || pos.y < 0 || pos.y > VoxelData.ChunkHeight)
        {
            return 0;
        }
        if (_chunks[chunkCoord.x, chunkCoord.z] != null && _chunks[chunkCoord.x, chunkCoord.z].IsVoxelMapPopulated)
        {
            return _chunks[chunkCoord.x, chunkCoord.z].GetVoxel(pos);
        }
        return 0;
    }

    public bool TryGetSelectionShape(Vector3Int position, out ushort voxel, out VoxelSelectionShape shape)
    {
        voxel = 0;
        shape = default;
        if (position.y < 0 || position.y >= VoxelData.ChunkHeight)
            return false;

        int chunkX = Mathf.FloorToInt((float)position.x / VoxelData.ChunkWidth);
        int chunkZ = Mathf.FloorToInt((float)position.z / VoxelData.ChunkWidth);
        if (!IsChunkInWorld(chunkX, chunkZ))
            return false;

        Chunk chunk = _chunks[chunkX, chunkZ];
        if (chunk == null || !chunk.IsVoxelMapPopulated)
            return false;

        voxel = chunk.VoxelMap[position.x - chunkX * VoxelData.ChunkWidth, position.y,
            position.z - chunkZ * VoxelData.ChunkWidth];
        byte id = VoxelUtils.GetBlockID(voxel);
        if (id == 0 || !BlockRegistry.Types.TryGetValue((Items)id, out BlockType block))
            return false;

        byte state = VoxelUtils.GetBlockState(voxel);
        shape = block.GetSelectionShape != null
            ? block.GetSelectionShape(state)
            : new VoxelSelectionShape(block.GetCollisionBounds(state));
        return shape.BoxCount > 0;
    }

    public byte GetVoxelState(Vector3 pos)
    {
        ChunkCoord chunkCoord = new ChunkCoord(pos);
        if (!IsChunkInWorld(chunkCoord.x, chunkCoord.z) || pos.y < 0 || pos.y > VoxelData.ChunkHeight)
        {
            return 0;
        }
        if (_chunks[chunkCoord.x, chunkCoord.z] != null && _chunks[chunkCoord.x, chunkCoord.z].IsVoxelMapPopulated)
        {
            return _chunks[chunkCoord.x, chunkCoord.z].GetVoxelState(pos);
        }
        return 0;
    }

    #endregion

    #region Terrain Generation




    float GetTerrainHeight(Vector3 pos, RuntimeBiome biome)
    {
        float height = biome.SolidGroundHeight;

        for (int i = 0; i < biomeNoiseOctaves[biome].Count; i++)
        {
            float noise = biomeNoiseOctaves[biome][i].GetNoise(pos.x, pos.z) * biome.NoiseOctaves[i].Amplitude / 2;
            height += noise;
        }



        return height;
    }

    float GetSmoothedHeight(Vector3 pos)
    {
        int chunkSize = VoxelData.ChunkWidth;

        int chunkX = Mathf.FloorToInt(pos.x / chunkSize);
        int chunkZ = Mathf.FloorToInt(pos.z / chunkSize);

        float localX = (pos.x % chunkSize) / chunkSize;
        float localZ = (pos.z % chunkSize) / chunkSize;

        Dictionary<RuntimeBiome, float> biomeWeightSums = new Dictionary<RuntimeBiome, float>();

        float sharpness = 1.2f;

        float Weighted(float value)
        {
            return Mathf.Pow(value, sharpness);
        }

        void AddBiomeWeight(int dx, int dz, float weight)
        {
            int cx = chunkX + dx;
            int cz = chunkZ + dz;

            if (cx < 0 || cz < 0 || cx >= biomeMap.GetLength(0) || cz >= biomeMap.GetLength(1))
                return;

            int biomeIndex = biomeMap[cx, cz];
            RuntimeBiome biome;

            if (biomeIndex == -1)
            {
                // Если биом не определен, генерируем новый
                biomeIndex = Noise.GetBiomeAt(cx, cz, Seed, biomeSize, biomes.Length, 0.1f, 0.1f);
                biomeMap[cx, cz] = biomeIndex;
                biome = biomes[biomeIndex];
            }
            else if (biomeIndex < specialBiomes.Length)
            {
                // Если это specialBiome, используем его
                biome = specialBiomes[biomeIndex];
            }
            else
            {
                biome = biomes[biomeIndex];
            }

            if (!biomeWeightSums.ContainsKey(biome))
                biomeWeightSums[biome] = 0f;

            biomeWeightSums[biome] += weight;
        }

        // Проверяем все 4 соседних чанка для сглаживания
        AddBiomeWeight(0, 0, Weighted((1 - localX) * (1 - localZ)));
        AddBiomeWeight(1, 0, Weighted(localX * (1 - localZ)));
        AddBiomeWeight(0, 1, Weighted((1 - localX) * localZ));
        AddBiomeWeight(1, 1, Weighted(localX * localZ));

        float totalWeight = biomeWeightSums.Values.Sum();
        if (totalWeight > 0f)
        {
            foreach (var key in biomeWeightSums.Keys.ToList())
            {
                biomeWeightSums[key] /= totalWeight;
            }
        }

        float finalHeight = 0f;
        foreach (var kvp in biomeWeightSums)
        {
            RuntimeBiome biome = kvp.Key;
            float weight = kvp.Value;
            float height = GetTerrainHeight(pos, biome);
            finalHeight += height * weight;
        }

        return finalHeight;
    }



    private byte GenerateVoxelByBiome(Vector3 pos, RuntimeBiome dominantBiome, Chunk chunk, Queue<VoxelMod> structureModifications = null)
    {
        Items voxelValue = 0;
        float terrainHeight = 0;

        float[,] terrainMap = chunk.terrainMap;





        if (voxelValue != Items.Stone)
        {
            int x = Mathf.FloorToInt(pos.x) % VoxelData.ChunkWidth;
            int z = Mathf.FloorToInt(pos.z) % VoxelData.ChunkWidth;

            if (x < 0) x += VoxelData.ChunkWidth;
            if (z < 0) z += VoxelData.ChunkWidth;

            if (terrainMap[x, z] == -1f)
            {
                terrainMap[x, z] = GetSmoothedHeight(pos);
            }

            terrainHeight = terrainMap[x, z];
            float distanceToSurface = terrainHeight - pos.y;

            if (distanceToSurface < 0f)
                voxelValue = Items.Empty;

            else if (distanceToSurface < 1f)
            {
                voxelValue = dominantBiome.Key == "minecraft:mountains" && pos.y >= 75f
                    ? Items.SnowBlock : dominantBiome.TopBlock;
            }
            else if (distanceToSurface < 4f)
            {
                voxelValue = dominantBiome.UnderBlock;
            }
            else
            {
                voxelValue = dominantBiome.BaseBlock;
            }


        }

        if (dominantBiome.Trees.Length > 0)
        {

            if (Mathf.FloorToInt(terrainHeight) == Mathf.FloorToInt(pos.y) && voxelValue != Items.Empty)
            {
                if (Noise.Get2DPerlin(new Vector2(pos.x, pos.z), Seed, dominantBiome.TreeZoneScale) > dominantBiome.TreeZoneThreshold)
                {
                    if (Noise.Get2DPerlin(new Vector2(pos.x, pos.z), Seed, dominantBiome.TreePlacementScale) > dominantBiome.TreePlacementThreshold)
                    {

                        int index = Random.Range(0, dominantBiome.Trees.Length);
                        Structure.MakeTree(pos, structureModifications ?? _modifications, dominantBiome.Trees[index]);
                    }
                }
            }

        }

        return (byte)voxelValue;




    }

    public byte GenerateVoxel(Vector3 pos, Chunk chunk)
    {
        return GenerateVoxel(pos, chunk, null);
    }

    public void ConfigureSessionMode(bool isOnline)
    {
        if (hasStarted)
            throw new System.InvalidOperationException("World session mode must be configured before Start");
        IsOnlineWorld = isOnline;
    }

    public int ResynchronizeActiveOnlineChunks()
    {
        if (!IsOnlineWorld)
            return 0;

        int invalidated = 0;
        foreach (ChunkCoord coord in _activeChunks)
        {
            Chunk chunk = _chunks[coord.x, coord.z];
            if (chunk == null || !chunk.IsVoxelMapPopulated)
                continue;

            // A reconnected server session has no chunk subscriptions. Marking the
            // existing chunks as awaiting data makes ChunkGeneratorLoop request
            // authoritative snapshots again without destroying their current meshes.
            chunk.IsVoxelMapPopulated = false;
            invalidated++;
        }

        if (invalidated > 0)
            Debug.Log($"Resynchronizing {invalidated} active chunks after reconnect");
        return invalidated;
    }

    public void OnChunkVoxelMapReady(Chunk chunk)
    {
        if (chunk == null || !chunk.IsVoxelMapPopulated)
            return;

        chunk.MarkAllSlicesDirty();
        chunk.needToUpdate = true;
        int x = chunk.Coord.x;
        int z = chunk.Coord.z;
        ChunkLoaded?.Invoke(new ChunkPosition(x, z));
        ChunkInvalidated?.Invoke(new ChunkPosition(x, z));
        MarkLoadedNeighborsForUpdate(x, z);
    }

    private void MarkLoadedNeighborsForUpdate(int sourceX, int sourceZ)
    {
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (dx == 0 && dz == 0) continue;
            MarkLoadedNeighborForUpdate(sourceX + dx, sourceZ + dz, -dx, -dz);
        }
    }

    private void MarkLoadedNeighborForUpdate(int x, int z, int dx, int dz)
    {
        if (x < 0 || z < 0 || x >= VoxelData.WorldSizeInChunks || z >= VoxelData.WorldSizeInChunks)
            return;
        Chunk neighbor = _chunks[x, z];
        if (neighbor != null && neighbor.MarkBoundarySlicesDirty(dx, dz))
        {
            if (_activeChunks.Exists(active => active.x == x && active.z == z))
                neighbor.needToUpdate = true;
            ChunkInvalidated?.Invoke(new ChunkPosition(x, z));
        }
    }

    public byte GenerateVoxel(Vector3 pos, Chunk chunk, Queue<VoxelMod> structureModifications)
    {
        if (!IsOnlineWorld && localVoxelGenerator != null)
        {
            if (!IsVoxelInWorld(pos)) return (byte)Items.Empty;
            if (localVoxelGenerator.TryGenerate(new BlockPosition(Mathf.FloorToInt(pos.x),
                    Mathf.FloorToInt(pos.y), Mathf.FloorToInt(pos.z)), Seed, out byte blockId))
                return blockId;
        }
        EnsureRuntimeBiomes();
        int yPos = Mathf.FloorToInt(pos.y);

        if (!IsVoxelInWorld(pos))
            return (byte)Items.Empty;

        if (yPos == 0)
            return (byte)Items.Bedrock;

        int chunkSize = VoxelData.ChunkWidth;

        int chunkX = Mathf.FloorToInt(pos.x / chunkSize);
        int chunkZ = Mathf.FloorToInt(pos.z / chunkSize);

        float localX = (pos.x % chunkSize) / chunkSize;
        float localZ = (pos.z % chunkSize) / chunkSize;

        int localVoxelX = Mathf.FloorToInt(pos.x) % chunkSize;
        int localVoxelZ = Mathf.FloorToInt(pos.z) % chunkSize;

        if (localVoxelX < 0) localVoxelX += chunkSize;
        if (localVoxelZ < 0) localVoxelZ += chunkSize;

        RuntimeBiome dominantBiome = chunk.biomeMap[localVoxelX, localVoxelZ];

        if (dominantBiome == null)
        {
            Dictionary<RuntimeBiome, float> biomeWeightSums = new Dictionary<RuntimeBiome, float>();

            void AddBiomeWeight(int dx, int dz, float weight)
            {
                int cx = chunkX + dx;
                int cz = chunkZ + dz;

                if (cx < 0 || cz < 0 || cx >= biomeMap.GetLength(0) || cz >= biomeMap.GetLength(1))
                    return;

                int biomeIndex = biomeMap[cx, cz];

                // Проверяем, является ли биом специальным
                if (biomeIndex != -1 && biomeIndex < specialBiomes.Length)
                {
                    // Используем specialBiome
                    RuntimeBiome biome = specialBiomes[biomeIndex];
                    if (!biomeWeightSums.ContainsKey(biome))
                        biomeWeightSums[biome] = 0f;
                    biomeWeightSums[biome] += weight;
                    return;
                }

                if (biomeIndex == -1)
                {
                    biomeIndex = Noise.GetBiomeAt(cx, cz, Seed, biomeSize, biomes.Length, 0.1f, 0.1f);
                    biomeMap[cx, cz] = biomeIndex;
                }

                if (biomeIndex >= 0 && biomeIndex < biomes.Length)
                {
                    RuntimeBiome biome = biomes[biomeIndex];
                    if (!biomeWeightSums.ContainsKey(biome))
                        biomeWeightSums[biome] = 0f;
                    biomeWeightSums[biome] += weight;
                }
            }

            AddBiomeWeight(0, 0, (1 - localX) * (1 - localZ));
            AddBiomeWeight(1, 0, localX * (1 - localZ));
            AddBiomeWeight(0, 1, (1 - localX) * localZ);
            AddBiomeWeight(1, 1, localX * localZ);

            float maxWeight = -1f;
            foreach (var kvp in biomeWeightSums)
            {
                if (kvp.Value > maxWeight)
                {
                    maxWeight = kvp.Value;
                    dominantBiome = kvp.Key;
                }
            }

            // Если dominantBiome все еще null, используем первый JSON biome.
            if (dominantBiome == null && biomes.Length > 0)
            {
                dominantBiome = biomes[0];
            }

            chunk.biomeMap[localVoxelX, localVoxelZ] = dominantBiome;
        }

        return GenerateVoxelByBiome(pos, dominantBiome, chunk, structureModifications);
    }

    public void PrepareDataOnlyGeneration(int seed)
    {
        Seed = seed;
        Random.InitState(seed);
        biomeNoiseOctaves.Clear();
        ActualizeBiomNoises();
        GenerateBiomMap();
    }

    public void BeginOfflinePregeneration(int seed)
    {
        if (IsOnlineWorld || offlinePregenerationRunning)
            throw new System.InvalidOperationException("Offline pregeneration is already running or the world is online");
        offlinePregenerationRunning = true;
        generationId++;
        chunksToGenerate.Clear();
        PrepareDataOnlyGeneration(seed);
    }

    public IEnumerator FinishOfflinePregeneration()
    {
        globalWorldSave.Clear();
        _modifications.Clear();
        generationId++;
        chunksToGenerate.Clear();
        viewDistanceDirty = true;

        int refreshed = 0;
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
        {
            Chunk chunk = _chunks[x, z];
            if (chunk == null) continue;
            string key = $"Chunk{x}_{z}";
            if (persistLocalChunks && ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key)))
            {
                chunk.ReloadChunkDataFromPlayerPrefs();
                OnChunkVoxelMapReady(chunk);
            }
            else
                chunk.ResetForOfflineRegeneration();

            if (++refreshed % 8 == 0)
                yield return null;
        }

        offlinePregenerationRunning = false;
    }

    public void GenerateUnderground(Chunk chunk)
    {
        ApplyUnderground(chunk.VoxelMap, chunk);
    }

    private void ApplyUnderground(ushort[,,] map, Chunk chunk)
    {
        if (localVoxelGenerator != null) return;
        EnsureRuntimeBiomes();
        UndergroundGenerator.ApplyOres(map, chunk.Coord.x, chunk.Coord.z, Seed, GetUndergroundSourceBiome);
        if (Application.isEditor || Debug.isDebugBuild)
            UndergroundGenerator.ApplyCaves(map, chunk.terrainMap, chunk.Coord.x, chunk.Coord.z, Seed);
    }

    private RuntimeBiome GetUndergroundSourceBiome(int chunkX, int chunkZ)
    {
        if (chunkX < 0 || chunkZ < 0 || chunkX >= VoxelData.WorldSizeInChunks || chunkZ >= VoxelData.WorldSizeInChunks)
            return null;
        int biomeIndex = biomeMap[chunkX, chunkZ];
        if (biomeIndex >= 0 && biomeIndex < specialBiomes.Length)
            return specialBiomes[biomeIndex];
        if (biomeIndex == -1)
        {
            biomeIndex = Noise.GetBiomeAt(chunkX, chunkZ, Seed, biomeSize, biomes.Length, 0.1f, 0.1f);
            biomeMap[chunkX, chunkZ] = biomeIndex;
        }
        return biomeIndex >= 0 && biomeIndex < biomes.Length ? biomes[biomeIndex] : null;
    }

    public Chunk CreateDataOnlyChunk(int chunkX, int chunkZ)
    {
        var chunk = new Chunk(new ChunkCoord(chunkX, chunkZ), this, false);
        for (int x = 0; x < VoxelData.ChunkWidth; x++)
        for (int z = 0; z < VoxelData.ChunkWidth; z++)
            chunk.terrainMap[x, z] = -1f;
        return chunk;
    }
    public void EnqueueVoxelMods(IReadOnlyList<VoxelMod> mods, bool lazy = true)
    {
        if (mods == null || mods.Count == 0)
            return;

        HashSet<Chunk> touchedChunks = new();

        foreach (var mod in mods)
        {
            Vector3 worldPos = mod.Position;

            Chunk mainChunk = GetChunkFromVector3(worldPos);
            if (mainChunk == null || !mainChunk.IsVoxelMapPopulated)
                continue;

            // основной чанк
            mainChunk.Modifications.Enqueue(mod);
            touchedChunks.Add(mainChunk);

            // проверка границ чанка → соседи
            EnqueueToNeighborChunks(mainChunk, mod, touchedChunks);
        }

        // один апдейт на чанк
        foreach (var chunk in touchedChunks)
            chunk.UpdateChunk(lazyMode: lazy);
    }

    private void EnqueueToNeighborChunks(Chunk chunk,VoxelMod mod,HashSet<Chunk> touched)
    {
        Vector3 worldPos = mod.Position;

        int lx = Mathf.FloorToInt(worldPos.x - chunk.Position.x);
        int lz = Mathf.FloorToInt(worldPos.z - chunk.Position.z);

        // X-
        if (lx == 0)
            TryEnqueueNeighbor(worldPos + Vector3.left, mod, touched);

        // X+
        if (lx == VoxelData.ChunkWidth - 1)
            TryEnqueueNeighbor(worldPos + Vector3.right, mod, touched);

        // Z-
        if (lz == 0)
            TryEnqueueNeighbor(worldPos + Vector3.back, mod, touched);

        // Z+
        if (lz == VoxelData.ChunkWidth - 1)
            TryEnqueueNeighbor(worldPos + Vector3.forward, mod, touched);
    }
    private void TryEnqueueNeighbor(Vector3 neighborWorldPos,VoxelMod mod,HashSet<Chunk> touched)
    {
        Chunk neighbor = GetChunkFromVector3(neighborWorldPos);
        if (neighbor == null || !neighbor.IsVoxelMapPopulated)
            return;

        neighbor.Modifications.Enqueue(mod);
        touched.Add(neighbor);
    }



    #endregion

















    public MiniBlock GenerateRemoteDrop(uint entityId, Items item, int count, Vector3 position)
    {
        MiniBlock drop = Instantiate(DirtBlock, position, Quaternion.identity).GetComponent<MiniBlock>();
        drop.InitializeRemoteDrop(this, entityId);
        drop.Block = item;
        drop.BlockCount = count;
        drop.GenerateMeshFromBlock();
        return drop;
    }

    public MiniBlock GeneratePersistedDrop(Items item, int count, Vector3 position, string id,
        long expiresAtUnixMilliseconds)
    {
        MiniBlock drop = Instantiate(DirtBlock, position, Quaternion.identity).GetComponent<MiniBlock>();
        drop.Initialize(this, inventory, expiresAtUnixMilliseconds);
        drop.Block = item;
        drop.BlockCount = count;
        drop.id = id;
        drop.GenerateMeshFromBlock();
        return drop;
    }

    public void GenerateBlock(InventoryItem block, Vector3 pos, bool isSource, string newID, bool fixedPos, bool useParticles)
    {
        Debug.Log(pos.ToString());
        string id = "";

        GameObject selectedBlock = DirtBlock;


        selectedBlock = DirtBlock;

        Vector3 updatedPos = new Vector3(pos.x + 0.5f, pos.y + 0.5f, pos.z + 0.5f);
        if (fixedPos)
        {
            updatedPos = pos;
        }

        if (isSource)
        {
            id = System.Guid.NewGuid().ToString();


            if (useParticles)
            {
                var particle = Instantiate(BlockParticles, updatedPos, Quaternion.identity);
                Destroy(particle, 3f);
            }
            MiniBlock obj = Instantiate(selectedBlock, updatedPos, Quaternion.identity).GetComponent<MiniBlock>();
            obj.Initialize(this, inventory);
            obj.Block = block.Item;
            obj.BlockCount = block.Count;
            obj.id = id;
            obj.GenerateMeshFromBlock();
            OfflineDropPersistence.Track(obj);
        }







    }










    #region Save/Load

    [ContextMenu("CheckSaveSize")]
    public void CheckSaveSize()
    {
        long memorySize = 0;
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        {
            for (int y = 0; y < VoxelData.WorldSizeInChunks; y++)
            {
                string key = "Chunk" + x + "_" + y;
                string map;
                long mapsMemorySize = 0;

                if (ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key)))
                {

                    Debug.Log(key);
                    map = ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(key));

                    mapsMemorySize = System.Text.Encoding.Unicode.GetByteCount(map);
                    Debug.Log(mapsMemorySize);

                }
                memorySize += mapsMemorySize;

            }
        }
        Debug.Log($"Общая занятая память {memorySize} байт");
    }

    [ContextMenu("SaveActiveRegion")]
    public void SaveActiveRegion()
    {
        if (!IsOnlineWorld && !persistLocalChunks) return;
        foreach (var c in _activeChunks)
        {
            Chunk chunk = _chunks[c.x, c.z];
            if (chunk != null)
            {
                Debug.Log($"Saving chunk at {c.x}, {c.z}");
                chunk.SaveChunkData();
            }
        }
        ClientCloudPlayerPrefs.Save();
    }

    private void SavePlayerPosition()
    {
        string playerPos = "";
        float x, y, z;
        x = Player.position.x;
        y = Player.position.y;
        z = Player.position.z;

        playerPos = $"{x}/{y}/{z}";

        ClientCloudPlayerPrefs.SetString(LocalGameSaveKeys.For("PlayerPos"), playerPos);
        ClientCloudPlayerPrefs.Save();
    }

    private void LoadPlayerPosition()
    {

        if (ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For("PlayerPos")))
        {
            loadedOfflinePlayerPosition = true;
            float x, y, z;
            string[] playerPos = ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For("PlayerPos")).Split('/');
            x = float.Parse(playerPos[0]);
            y = float.Parse(playerPos[1]);
            z = float.Parse(playerPos[2]);




            Player.position = new Vector3(x, y, z);
        }
        else
        {
            loadedOfflinePlayerPosition = false;
            Player.position = offlineSafeSpawn;
        }
    }

    private IEnumerator ResolveOfflineSafeSpawnRoutine()
    {
        // Keep the first position near the world centre while chunks around it
        // stream in. The same resolved position is then used by local respawn.
        var random = new System.Random(Seed ^ 0x51AFC);
        const int attempts = 128;
        const int radius = 128;
        for (int frame = 0; frame < 600; frame++)
        {
            bool waitingForChunks = false;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                double angle = random.NextDouble() * System.Math.PI * 2d;
                double distance = System.Math.Sqrt(random.NextDouble()) * radius;
                int x = Mathf.RoundToInt(VoxelData.WorldSizeInBlocks * 0.5f + (float)(System.Math.Cos(angle) * distance));
                int z = Mathf.RoundToInt(VoxelData.WorldSizeInBlocks * 0.5f + (float)(System.Math.Sin(angle) * distance));
                ChunkCoord coord = new ChunkCoord(new Vector3(x, 0, z));
                if (!IsChunkInWorld(coord.x, coord.z)) continue;
                Chunk chunk = _chunks[coord.x, coord.z];
                if (chunk == null || !chunk.IsVoxelMapPopulated) { waitingForChunks = true; continue; }
                if (!TryGetSafeOfflineSpawn(x, z, out Vector3 spawn)) continue;
                offlineSafeSpawn = spawn;
                if (!loadedOfflinePlayerPosition && Player != null) Player.position = spawn;
                Debug.Log($"Resolved offline safe spawn at {spawn}");
                yield break;
            }
            if (!waitingForChunks) break;
            yield return null;
        }
        Debug.LogWarning("Could not resolve an offline safe spawn; using the centre fallback");
    }

    private bool TryGetSafeOfflineSpawn(int x, int z, out Vector3 spawn)
    {
        for (int surfaceY = VoxelData.ChunkHeight - 3; surfaceY >= 0; surfaceY--)
        {
            byte surfaceId = GetVoxelID(new Vector3(x, surfaceY, z));
            if (surfaceId == 0 || !BlockRegistry.Types.TryGetValue((Items)surfaceId, out BlockType block) ||
                block.Category != BlockCategory.Solid || block.Name.IndexOf("leaves", System.StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            if (GetVoxelID(new Vector3(x, surfaceY + 1, z)) != 0 || GetVoxelID(new Vector3(x, surfaceY + 2, z)) != 0)
                continue;
            spawn = new Vector3(x, surfaceY + 1, z);
            return true;
        }
        spawn = default;
        return false;
    }

    private void LoadPlayerData()
    {
        LoadPlayerPosition();
    }
    private IEnumerator WorldSaver()
    {
        while (true)
        {
            yield return new WaitForSeconds(5);
            SaveDirtyChunks();
            SavePlayerPosition();
        }
    }

    private void SaveDirtyChunks()
    {
        if (IsOnlineWorld || offlinePregenerationRunning || !persistLocalChunks) return;
        bool changed = false;
        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
        {
            Chunk chunk = _chunks[x, z];
            if (chunk == null || !chunk.IsVoxelMapPopulated || !chunk.IsSaveDirty) continue;
            chunk.SaveChunkData();
            changed = true;
        }
        if (changed) ClientCloudPlayerPrefs.Save();
    }

    public void FlushOfflineChunkChanges()
    {
        SaveDirtyChunks();
    }

    public void FlushOfflineState()
    {
        if (IsOnlineWorld) return;
        SaveDirtyChunks();
        if (Player != null) SavePlayerPosition();
    }

    private void OnApplicationQuit()
    {
        if (IsOnlineWorld) return;
        SaveDirtyChunks();
        if (Player != null) SavePlayerPosition();
    }



    public void SetChunkFromU16Cube(int cx, int cz, ushort[,,] blocks)
    {
        Chunk chunk = _chunks[cx, cz];

        if (chunk != null)
        {
            chunk.VoxelMap = blocks;

            chunk.MarkAllSlicesDirty();
            chunk.UpdateChunk();

            chunk.IsVoxelMapPopulated = true;
        }


    }




    public static Texture2DArray BuildArrayFromAtlas(Texture2D atlas)
    {
        int logicalTiles = VoxelData.TextureAtlasSizeInBlocks / 2; // 10
        int tileSize = atlas.width / VoxelData.TextureAtlasSizeInBlocks;
        int layers = logicalTiles * logicalTiles; // 100

        Texture2DArray array = new Texture2DArray(
            tileSize,
            tileSize,
            layers,
            TextureFormat.RGBA32,
            false
        );

        for (int textureId = 0; textureId < layers; textureId++)
        {
            int row = textureId / logicalTiles;
            int col = textureId % logicalTiles;

            int x = col * tileSize * 2;
            int y = atlas.height - (row * 2 + 1) * tileSize;

            Color[] pixels = atlas.GetPixels(x, y, tileSize, tileSize);

            Texture2D tmp = new Texture2D(tileSize, tileSize, TextureFormat.RGBA32, false);
            tmp.SetPixels(pixels);
            tmp.Apply();

            Graphics.CopyTexture(tmp, 0, 0, array, textureId, 0);
            Object.Destroy(tmp);
        }

        array.filterMode = FilterMode.Point;
        array.wrapMode = TextureWrapMode.Clamp;

        return array;
    }











    #endregion


    [ContextMenu("DumpPlayerPrefsChunksToFile")]
    public void DumpPlayerPrefsChunksToFile()
    {
        string path = Path.Combine(Application.dataPath, "GlobalSaveDump.txt");

        using StreamWriter writer = new StreamWriter(path, false);

        writer.WriteLine("{");

        bool first = true;

        for (int x = 0; x < VoxelData.WorldSizeInChunks; x++)
        {
            for (int z = 0; z < VoxelData.WorldSizeInChunks; z++)
            {
                string key = $"Chunk{x}_{z}";

                if (!ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(key)))
                    continue;

                string value = ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(key));
                if (string.IsNullOrEmpty(value))
                    continue;

                if (!first)
                    writer.WriteLine(",");

                first = false;

                writer.Write($"    {{ \"{key}\", \"{value}\" }}");
            }
        }

        writer.WriteLine();
        writer.WriteLine("};");

        writer.Flush();

        Debug.Log($"Global save dump written to: {path}");
    }




    //----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------
}





public class ChunkCoord
{
    public int x;
    public int z;

    public ChunkCoord()
    {
        x = 0;
        z = 0;
    }

    public ChunkCoord(int x, int z)
    {
        this.x = x;
        this.z = z;
    }

    public ChunkCoord(Vector3 pos)
    {
        int xCheck = Mathf.FloorToInt(pos.x);
        int zCheck = Mathf.FloorToInt(pos.z);

        x = xCheck / VoxelData.ChunkWidth;
        z = zCheck / VoxelData.ChunkWidth;
    }

    public bool Equals(ChunkCoord other)
    {
        if (other == null)
        {
            return false;
        }
        if (other.x == x && other.z == z)
        {
            return true;
        }
        return false;
    }




}

public class VoxelMod
{
    public Vector3 Position;
    public Items BlockId;

    public VoxelMod()
    {
        Position = new Vector3();
        BlockId = Items.Empty;
    }

    public VoxelMod(Vector3 pos, Items id)
    {
        Position = pos;
        BlockId = id;
    }
}




