using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A target found by one of the runtime's targeting providers.</summary>
public readonly struct ClientEntityTarget
{
    public readonly ClientEntityIdentity Entity;
    public readonly Vector3 Point;
    public readonly Vector3 Normal;
    public readonly float Distance;
    public readonly Collider Collider;

    public ClientEntityTarget(ClientEntityIdentity entity, Vector3 point, Vector3 normal,
        float distance, Collider collider)
    {
        Entity = entity;
        Point = point;
        Normal = normal;
        Distance = distance;
        Collider = collider;
    }
}

public readonly struct ClientEntityTargetQuery
{
    public readonly Ray Ray;
    public readonly float MaxDistance;
    public readonly LayerMask Layers;
    public readonly QueryTriggerInteraction TriggerInteraction;

    public ClientEntityTargetQuery(Ray ray, float maxDistance, LayerMask layers,
        QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore)
    {
        Ray = ray;
        MaxDistance = Mathf.Max(0f, maxDistance);
        Layers = layers;
        TriggerInteraction = triggerInteraction;
    }
}

/// <summary>Providers can implement physics, voxel, grid, or other game-specific selection.</summary>
public interface IClientEntityTargetProvider
{
    bool TryResolve(ClientEntityTargetQuery query, IClientEntityRegistry entities, out ClientEntityTarget target);
}

public interface IClientEntityTargetResolver
{
    IDisposable RegisterProvider(IClientEntityTargetProvider provider, int priority = 0);
    bool TryResolve(ClientEntityTargetQuery query, out ClientEntityTarget target);
}

/// <summary>Base for game-specific targeting providers registered for one runtime's lifetime.</summary>
public abstract class ClientEntityTargetProviderModule : ClientGameModuleBehaviour, IClientEntityTargetProvider
{
    [SerializeField] private int priority;
    private IDisposable registration;

    public sealed override void Initialize(ClientGameModuleContext context)
    {
        IClientEntityTargetResolver resolver = context.Require<IClientEntityTargetResolver>();
        registration = resolver.RegisterProvider(this, priority);
        context.Require<IClientGameResourceScope>().Own(registration);
        InitializeProvider(context);
    }

    protected virtual void InitializeProvider(ClientGameModuleContext context) { }
    public abstract bool TryResolve(ClientEntityTargetQuery query, IClientEntityRegistry entities,
        out ClientEntityTarget target);

    public override void StopModule()
    {
        registration?.Dispose();
        registration = null;
    }
}

/// <summary>Tries providers by priority; each provider chooses the nearest target in its own space.</summary>
public sealed class ClientEntityTargetResolver : IClientEntityTargetResolver, IDisposable
{
    private sealed class Entry
    {
        public int Priority;
        public long Order;
        public IClientEntityTargetProvider Provider;
    }

    private sealed class Registration : IDisposable
    {
        private ClientEntityTargetResolver owner;
        private readonly Entry entry;
        public Registration(ClientEntityTargetResolver owner, Entry entry)
        {
            this.owner = owner;
            this.entry = entry;
        }
        public void Dispose()
        {
            if (owner == null) return;
            owner.providers.Remove(entry);
            owner = null;
        }
    }

    private readonly IClientEntityRegistry entities;
    private readonly List<Entry> providers = new List<Entry>();
    private long nextOrder;

    public ClientEntityTargetResolver(IClientEntityRegistry entities)
    {
        this.entities = entities ?? throw new ArgumentNullException(nameof(entities));
    }

    public IDisposable RegisterProvider(IClientEntityTargetProvider provider, int priority = 0)
    {
        if (provider == null) throw new ArgumentNullException(nameof(provider));
        var entry = new Entry { Priority = priority, Order = nextOrder++, Provider = provider };
        providers.Add(entry);
        providers.Sort((a, b) =>
        {
            int byPriority = b.Priority.CompareTo(a.Priority);
            return byPriority != 0 ? byPriority : a.Order.CompareTo(b.Order);
        });
        return new Registration(this, entry);
    }

    public bool TryResolve(ClientEntityTargetQuery query, out ClientEntityTarget target)
    {
        target = default;
        for (int i = 0; i < providers.Count; i++)
        {
            if (!providers[i].Provider.TryResolve(query, entities, out ClientEntityTarget candidate) ||
                candidate.Entity == null || candidate.Distance < 0f || candidate.Distance > query.MaxDistance ||
                !entities.TryGet(candidate.Entity.Id, out ClientEntityIdentity registered) ||
                registered != candidate.Entity) continue;
            target = candidate;
            return true;
        }
        return false;
    }

    public void Dispose() => providers.Clear();
}

/// <summary>Built-in Unity 3D physics target provider.</summary>
public sealed class PhysicsClientEntityTargetProvider : IClientEntityTargetProvider
{
    public bool TryResolve(ClientEntityTargetQuery query, IClientEntityRegistry entities,
        out ClientEntityTarget target)
    {
        target = default;
        if (!Physics.Raycast(query.Ray, out RaycastHit hit, query.MaxDistance,
                query.Layers, query.TriggerInteraction)) return false;
        ClientEntityIdentity identity = hit.collider.GetComponentInParent<ClientEntityIdentity>();
        if (identity == null || !entities.TryGet(identity.Id, out ClientEntityIdentity registered) ||
            registered != identity) return false;
        target = new ClientEntityTarget(identity, hit.point, hit.normal, hit.distance, hit.collider);
        return true;
    }
}
