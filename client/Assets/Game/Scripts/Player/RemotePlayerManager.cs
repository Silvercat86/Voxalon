using System.Collections.Generic;
using UnityEngine;

public sealed class RemotePlayerManager : MonoBehaviour, IEntityTargetResolver
{
    [SerializeField] private Material playerMaterial;
    [SerializeField] private float disconnectTimeoutSeconds = 15f;

    private readonly Dictionary<uint, RemotePlayerView> players = new Dictionary<uint, RemotePlayerView>();
    private readonly Dictionary<uint, ushort[]> equipment = new Dictionary<uint, ushort[]>();
    private readonly Dictionary<uint, ushort> heldItems = new Dictionary<uint, ushort>();
    private readonly Dictionary<uint, byte> equipmentGlint = new Dictionary<uint, byte>();
    private IEntitySource entitySource;
    private Transform playersRoot;
    private PlayerSkinMaterials skinMaterials;
    private Material dropBlockMaterial;

    private void Awake()
    {
        playersRoot = new GameObject("RemotePlayers").transform;
        playersRoot.SetParent(transform, false);

        if (playerMaterial == null)
            skinMaterials = PlayerSkinLibrary.Load("Skins/DefaultSkin");
    }

    public void Initialize(IEntitySource source, Material blockMaterial = null)
    {
        if (entitySource != null)
            return;
        dropBlockMaterial = blockMaterial;
        entitySource = source ?? throw new System.ArgumentNullException(nameof(source));
        entitySource.EntityStateChanged += OnPlayerStateReceived;
        entitySource.EntityRemoved += OnPlayerDespawnReceived;
        entitySource.EntityDamaged += OnEntityDamaged;
        entitySource.EntityRespawned += OnEntityRespawned;
        entitySource.EntityEquipmentChanged += OnEntityEquipmentChanged;
    }

    private void Update()
    {
        using (ClientPerformanceDiagnostics.RemotePlayerLifetime.Auto())
        {
        double expiredBefore = Time.realtimeSinceStartupAsDouble - disconnectTimeoutSeconds;
        List<uint> expired = null;

        foreach (KeyValuePair<uint, RemotePlayerView> entry in players)
        {
            if (entry.Value.LastPacketTime >= expiredBefore)
                continue;

            expired ??= new List<uint>();
            expired.Add(entry.Key);
        }

        if (expired == null)
            return;

        foreach (uint entityId in expired)
        {
            Destroy(players[entityId].gameObject);
            players.Remove(entityId);
        }

        ClientPerformanceDiagnostics.SetActiveRemotePlayers(players.Count);
        }
    }

    private void OnPlayerStateReceived(EntityStateEvent state)
    {
        if (state.EntityId == entitySource.LocalEntityId)
            return;

        RemotePlayerView view = GetOrCreatePlayer(state.EntityId);
        using (ClientPerformanceDiagnostics.RemotePlayerPushState.Auto())
            view.PushState(state);
    }

    private RemotePlayerView GetOrCreatePlayer(uint entityId)
    {
        if (players.TryGetValue(entityId, out RemotePlayerView existing))
            return existing;

        using (ClientPerformanceDiagnostics.RemotePlayerSpawn.Auto())
        {
            var playerObject = new GameObject($"RemotePlayer_{entityId}");
            playerObject.transform.SetParent(playersRoot, false);
            var view = playerObject.AddComponent<RemotePlayerView>();
            Material baseMaterial = playerMaterial != null ? playerMaterial : skinMaterials?.Base;
            view.Initialize(entityId, baseMaterial, skinMaterials?.Overlay, skinMaterials?.IsLegacy ?? false,
                dropBlockMaterial);
            players.Add(entityId, view);
            if (equipment.TryGetValue(entityId, out ushort[] itemIds))
                view.SetEquipment(itemIds, heldItems.TryGetValue(entityId, out ushort heldItem) ? heldItem : (ushort)0,
                    equipmentGlint.TryGetValue(entityId, out byte flags) ? flags : (byte)0);
            Debug.Log($"Spawned RemotePlayer_{entityId}");
            ClientPerformanceDiagnostics.SetActiveRemotePlayers(players.Count);
            return view;
        }
    }

    private void OnPlayerDespawnReceived(uint entityId)
    {
        if (!players.TryGetValue(entityId, out RemotePlayerView view))
            return;

        Destroy(view.gameObject);
        players.Remove(entityId);
        equipment.Remove(entityId);
        heldItems.Remove(entityId);
        equipmentGlint.Remove(entityId);
        ClientPerformanceDiagnostics.SetActiveRemotePlayers(players.Count);
    }

    private void OnEntityDamaged(EntityDamagedEvent damage)
    {
        if (players.TryGetValue(damage.TargetId, out RemotePlayerView view)) view.ShowDamageFlash();
    }
    private void OnEntityRespawned(EntityRespawnedEvent value)
    {
        if (value.EntityId == entitySource.LocalEntityId) return;
        GetOrCreatePlayer(value.EntityId).ApplyRespawn(value.Position.ToVector3());
    }
    private void OnEntityEquipmentChanged(EntityEquipmentEvent value)
    {
        equipment[value.EntityId] = value.ItemIds == null ? new ushort[4] : (ushort[])value.ItemIds.Clone();
        heldItems[value.EntityId] = value.HeldItemId;
        equipmentGlint[value.EntityId] = value.GlintFlags;
        if (players.TryGetValue(value.EntityId, out RemotePlayerView view))
            view.SetEquipment(value.ItemIds, value.HeldItemId, value.GlintFlags);
    }

    private void OnDestroy()
    {
        if (entitySource != null)
        {
            entitySource.EntityStateChanged -= OnPlayerStateReceived;
            entitySource.EntityRemoved -= OnPlayerDespawnReceived;
            entitySource.EntityDamaged -= OnEntityDamaged;
            entitySource.EntityRespawned -= OnEntityRespawned;
            entitySource.EntityEquipmentChanged -= OnEntityEquipmentChanged;
        }
        skinMaterials?.Destroy();
    }

    public bool IntersectsBlock(BlockPosition block)
    {
        foreach (RemotePlayerView view in players.Values)
        {
            Vector3 position = view.LatestPosition;
            if (BlockInteractionRules.BlockIntersectsPlayer(block, position.x, position.y, position.z))
                return true;
        }
        return false;
    }

    public bool TryResolveTarget(Ray ray, float reach, out uint entityId)
    {
        entityId = 0; float best = float.MaxValue;
        foreach (KeyValuePair<uint, RemotePlayerView> entry in players)
        {
            Vector3 offset = entry.Value.transform.position + Vector3.up - ray.origin;
            float along = Vector3.Dot(offset, ray.direction);
            if (along < 0f || along > reach) continue;
            float missSquared = (offset - ray.direction * along).sqrMagnitude;
            if (missSquared > .75f * .75f || along >= best) continue;
            best = along; entityId = entry.Key;
        }
        return entityId != 0;
    }
}
