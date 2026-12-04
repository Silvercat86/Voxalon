using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class MineGenerator : MonoBehaviour
{
    public string mineName = "Заброшенная шахта";
    [SerializeField] private int level = 1;

    public int Level => _state?.Level ?? level;

    public float TimeToNextUpdate =>
        _state?.GetTimeToRefresh(intervalSeconds) ?? intervalSeconds;

    [Header("Mine size (blocks)")]
    public Vector3Int size = new Vector3Int(6, 10, 4);

    [Header("Mirror axes")]
    public bool mirrorX = true;
    public bool mirrorZ = true;

    [Header("Generation interval (seconds)")]
    public float intervalSeconds = 60f;

    [Header("Block chances")]
    public BlockChance[] blocks;

    [Header("Debug Deactivate")]
    public bool deactivateGeneration = false;

    [Header("Debug volume")]
    [SerializeField] private bool showMineVolume = true;

    private MineState _state;
    private MineRuntime _runtime;

    private bool _isChunksLoaded;

    // фиксированный блочный origin
    private Vector3Int _blockOrigin => Vector3Int.FloorToInt(transform.position);

    // границы шахты в блоках
    private Vector3Int _mineMin;
    private Vector3Int _mineMax;

    // ===== visual volume =====
    private GameObject _volumeGO;
    private MeshRenderer _volumeRenderer;

    public Material outlineMaterial;

    // =========================================================

    private void Awake()
    {
        _state = new MineState(level);
        RebuildRuntime();
        CreateVisualVolume();
        UpdateVisualVolume();
    }

    private void Start()
    {
        if (World.Instance != null)
            World.Instance.mineGenerators.Add(this);

        MineDisplay display = GetComponent<MineDisplay>();
        if (display == null) display = gameObject.AddComponent<MineDisplay>();
        display.Bind(this);

        StartCoroutine(CheckChunks());
    }

    private void OnDestroy()
    {
        if (World.Instance != null)
            World.Instance.mineGenerators.Remove(this);

        if (_volumeGO != null)
            Destroy(_volumeGO);
    }

    private void Update()
    {
        if (!_isChunksLoaded)
            return;

        if (_state.AdvanceRefresh(Time.deltaTime, intervalSeconds))
        {
            GenerateMine();
        }
    }

    // =========================================================
    // CHUNK LOGIC
    // =========================================================

    private IEnumerator CheckChunks()
    {
        while (true)
        {
            yield return new WaitForSeconds(1f);

            bool loaded = AreAllMineChunksLoaded();

            if (loaded && !_isChunksLoaded)
            {
                _isChunksLoaded = true;

                if (!_state.HasGenerated)
                {
                    GenerateMine();
                    _state.MarkGenerated();
                }

                UpdateVisualVolume();
            }

            if (!loaded && _isChunksLoaded)
            {
                _isChunksLoaded = false;
                UpdateVisualVolume();
            }
        }
    }

    private bool AreAllMineChunksLoaded()
    {
        if (World.Instance == null)
            return false;

        int chunkSize = VoxelData.ChunkWidth;

        Vector3Int minChunk = new(
            Mathf.FloorToInt((float)_mineMin.x / chunkSize),
            0,
            Mathf.FloorToInt((float)_mineMin.z / chunkSize)
        );

        Vector3Int maxChunk = new(
            Mathf.FloorToInt((float)_mineMax.x / chunkSize),
            0,
            Mathf.FloorToInt((float)_mineMax.z / chunkSize)
        );

        for (int x = minChunk.x; x <= maxChunk.x; x++)
        {
            for (int z = minChunk.z; z <= maxChunk.z; z++)
            {
                if (World.Instance.GetChunkFromVector3(
                        new Vector3Int(x, 0, z) * chunkSize) == null)
                    return false;
            }
        }

        return true;
    }

    // =========================================================
    // BOUNDS
    // =========================================================

    private void RebuildRuntime()
    {
        Vector3Int right = Vector3Int.RoundToInt(transform.right);
        Vector3Int forward = Vector3Int.RoundToInt(transform.forward);

        _runtime = new MineRuntime(
            _blockOrigin,
            size,
            right,
            forward,
            mirrorX,
            mirrorZ,
            blocks,
            _state);

        _mineMin = _runtime.Min;
        _mineMax = _runtime.Max;

        UpdateVisualVolume();
    }

    // =========================================================
    // GENERATION
    // =========================================================

    private void GenerateMine()
    {
        if (deactivateGeneration)
            return;

        if (World.Instance == null)
            return;

        if (_runtime == null)
            RebuildRuntime();

        Transform player = World.Instance.Player;
        if (player != null && _runtime.Contains(player.position))
        {
            player.position = _runtime.Origin + Vector3.up * 2;
        }

        List<VoxelMod> mods = _runtime.Generate(() => UnityEngine.Random.value);

        World.Instance.EnqueueVoxelMods(mods, lazy: true);
    }

    // =========================================================
    // VISUAL VOLUME (GAME VIEW)
    // =========================================================

    private void CreateVisualVolume()
    {
        if (_volumeGO != null)
            return;

        _volumeGO = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _volumeGO.name = "MineVolume";
        _volumeGO.transform.SetParent(null);

        Destroy(_volumeGO.GetComponent<Collider>());

        _volumeRenderer = _volumeGO.GetComponent<MeshRenderer>();
        _volumeRenderer.material = outlineMaterial;
    }

    

    private void UpdateVisualVolume()
    {
        if (!showMineVolume)
        {
            if (_volumeGO != null)
                _volumeGO.SetActive(false);
            return;
        }

        CreateVisualVolume();
        _volumeGO.SetActive(true);

        Vector3 min = (Vector3)_mineMin;
        Vector3 max = (Vector3)_mineMax;

        // размер в блоках (включительно), поэтому +1
        Vector3 size = (max - min) + Vector3.one;

        // центр — min + половина размера
        Vector3 center = min + size * 0.5f;

        _volumeGO.transform.position = center+ Vector3.up;
        _volumeGO.transform.localScale = size;


       

        Color c = _isChunksLoaded
            ? new Color(0f, 1f, 0f, 0.15f)
            : new Color(1f, 0f, 0f, 0.15f);

        _volumeRenderer.material.color = c;
    }

    // =========================================================
    // UTILS
    // =========================================================

    public bool IsPositionInsideMine(Vector3 position)
    {
        if (_runtime == null)
            RebuildRuntime();

        return _runtime.Contains(position);
    }
}
