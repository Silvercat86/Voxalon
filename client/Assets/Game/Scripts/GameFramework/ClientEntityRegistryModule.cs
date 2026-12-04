using System.Collections.Generic;
using UnityEngine;

/// <summary>Indexes identities for one composed client runtime.</summary>
public sealed class ClientEntityRegistryModule : ClientGameModuleBehaviour, IClientEntityRegistry
{
    private readonly Dictionary<ClientEntityId, ClientEntityIdentity> byId = new Dictionary<ClientEntityId, ClientEntityIdentity>();
    private readonly List<ClientEntityIdentity> entities = new List<ClientEntityIdentity>();
    private IReadOnlyCollection<ClientEntityIdentity> readOnlyEntities;
    private Transform runtimeRoot;
    private bool stopping;

    public IReadOnlyCollection<ClientEntityIdentity> Entities => readOnlyEntities ??= entities.AsReadOnly();
    public event System.Action<ClientEntityIdentity> EntityRegistered;
    public event System.Action<ClientEntityIdentity> EntityUnregistered;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<IClientEntityRegistry>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        runtimeRoot = context.RuntimeRoot.transform;
        ClientEntityIdentity[] found = context.RuntimeRoot.GetComponentsInChildren<ClientEntityIdentity>(true);
        for (int i = 0; i < found.Length; i++) Register(found[i]);
    }

    public bool TryGet(ClientEntityId id, out ClientEntityIdentity entity)
        => byId.TryGetValue(id, out entity);

    public bool TryGetDescriptor(ClientEntityId id, out ClientEntityDescriptor descriptor)
    {
        if (byId.TryGetValue(id, out ClientEntityIdentity entity) && entity != null)
        {
            descriptor = entity.Describe();
            return true;
        }
        descriptor = default;
        return false;
    }

    public bool TryGetTransformState(ClientEntityId id, out ClientEntityTransformState state)
    {
        if (byId.TryGetValue(id, out ClientEntityIdentity entity) && entity != null)
        {
            state = entity.CaptureTransformState();
            return true;
        }
        state = default;
        return false;
    }

    public IReadOnlyList<ClientEntityIdentity> FindByKind(string kind)
    {
        var matches = new List<ClientEntityIdentity>();
        foreach (ClientEntityIdentity entity in entities)
            if (entity != null && string.Equals(entity.Kind, kind, System.StringComparison.OrdinalIgnoreCase))
                matches.Add(entity);
        return matches;
    }

    public IReadOnlyList<ClientEntityIdentity> FindInRadius(Vector3 position, float radius, string kind = null)
    {
        float radiusSquared = Mathf.Max(0f, radius) * Mathf.Max(0f, radius);
        var matches = new List<ClientEntityIdentity>();
        foreach (ClientEntityIdentity entity in entities)
        {
            if (entity == null || (!string.IsNullOrWhiteSpace(kind) &&
                !string.Equals(entity.Kind, kind, System.StringComparison.OrdinalIgnoreCase))) continue;
            if ((entity.transform.position - position).sqrMagnitude <= radiusSquared) matches.Add(entity);
        }
        return matches;
    }

    public bool TryGetComponent<T>(ClientEntityId id, out T component) where T : Component
    {
        component = null;
        return byId.TryGetValue(id, out ClientEntityIdentity entity) && entity != null &&
            entity.TryGetComponent(out component);
    }

    public void Register(ClientEntityIdentity entity)
    {
        if (stopping) throw new System.InvalidOperationException("The client entity registry is stopping");
        if (entity == null) return;
        ClientEntityId id = entity.Id;
        if (byId.TryGetValue(id, out ClientEntityIdentity existing))
        {
            if (existing == entity) return;
            throw new System.InvalidOperationException($"Duplicate runtime entity ID {id}");
        }
        byId.Add(id, entity);
        entities.Add(entity);
        entity.AttachRegistry(this);
        NotifyLifecycle(entity, registered: true);
        Notify(EntityRegistered, entity);
    }

    public void Unregister(ClientEntityIdentity entity)
    {
        // Unity overloads == null for objects in destruction. OnDestroy still needs
        // to remove the identity while its managed wrapper is available.
        if (ReferenceEquals(entity, null) || !byId.Remove(entity.Id)) return;
        for (int i = 0; i < entities.Count; i++)
        {
            if (!ReferenceEquals(entities[i], entity)) continue;
            entities.RemoveAt(i);
            break;
        }
        entity.DetachRegistry(this);
        NotifyLifecycle(entity, registered: false);
        Notify(EntityUnregistered, entity);
    }

    public ClientEntityIdentity Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
    {
        if (prefab == null) throw new System.ArgumentNullException(nameof(prefab));
        if (stopping || runtimeRoot == null)
            throw new System.InvalidOperationException("Entities can only be spawned while the owning runtime is active");
        Transform owner = parent != null ? parent : runtimeRoot;
        if (owner != runtimeRoot && !owner.IsChildOf(runtimeRoot))
            throw new System.ArgumentException("Spawned entities must remain under the owning runtime root", nameof(parent));
        // Keep the clone outside the active hierarchy until it has an ID and is
        // visible to entity queries. This lets Awake/OnEnable consumers safely
        // resolve the new identity as soon as Unity activates the entity.
        var stagingRoot = new GameObject($"{prefab.name}_SpawnStaging");
        stagingRoot.SetActive(false);
        stagingRoot.transform.SetParent(runtimeRoot, false);
        GameObject instance = null;
        try
        {
            instance = Instantiate(prefab, position, rotation, stagingRoot.transform);
            ClientEntityIdentity identity = instance.GetComponent<ClientEntityIdentity>();
            if (identity == null)
                throw new System.InvalidOperationException($"Entity prefab '{prefab.name}' needs ClientEntityIdentity on its root object");

            Register(identity);
            instance.transform.SetParent(owner, true);
            return identity;
        }
        catch
        {
            if (instance != null)
            {
                if (Application.isPlaying) Destroy(instance);
                else DestroyImmediate(instance);
            }
            throw;
        }
        finally
        {
            if (Application.isPlaying) Destroy(stagingRoot);
            else DestroyImmediate(stagingRoot);
        }
    }

    public bool Despawn(ClientEntityId id)
    {
        if (!byId.TryGetValue(id, out ClientEntityIdentity entity)) return false;
        Unregister(entity);
        if (entity != null)
        {
            if (Application.isPlaying) Destroy(entity.gameObject);
            else DestroyImmediate(entity.gameObject);
        }
        return true;
    }

    public override void StopModule()
    {
        stopping = true;
        while (entities.Count > 0)
            Unregister(entities[entities.Count - 1]);
        runtimeRoot = null;
    }

    private void Notify(System.Action<ClientEntityIdentity> listeners, ClientEntityIdentity entity)
    {
        if (listeners == null) return;
        foreach (System.Action<ClientEntityIdentity> listener in listeners.GetInvocationList())
        {
            try { listener(entity); }
            catch (System.Exception exception) { Debug.LogException(exception, this); }
        }
    }

    private void NotifyLifecycle(ClientEntityIdentity entity, bool registered)
    {
        if (entity == null) return;
        MonoBehaviour[] components = entity.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] is not IClientEntityLifecycle lifecycle) continue;
            try
            {
                if (registered) lifecycle.OnEntityRegistered(entity);
                else lifecycle.OnEntityUnregistered(entity);
            }
            catch (System.Exception exception) { Debug.LogException(exception, components[i]); }
        }
    }
}
