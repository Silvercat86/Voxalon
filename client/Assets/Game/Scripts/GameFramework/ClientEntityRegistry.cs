using System.Collections.Generic;
using UnityEngine;

/// <summary>A runtime-only entity handle. It is not a save or network identifier.</summary>
public readonly struct ClientEntityId
{
    public readonly int Value;
    public bool IsValid => Value != 0;

    public ClientEntityId(int value) => Value = value;
    public override string ToString() => Value.ToString();
    public override bool Equals(object obj) => obj is ClientEntityId other && other.Value == Value;
    public override int GetHashCode() => Value;
    public static bool operator ==(ClientEntityId left, ClientEntityId right) => left.Value == right.Value;
    public static bool operator !=(ClientEntityId left, ClientEntityId right) => left.Value != right.Value;
}

/// <summary>Renderer/transport-neutral classification of one runtime entity.</summary>
public readonly struct ClientEntityDescriptor
{
    public readonly ClientEntityId Id;
    public readonly string Kind;
    public readonly string Owner;

    public ClientEntityDescriptor(ClientEntityId id, string kind, string owner)
    {
        Id = id;
        Kind = kind ?? "entity";
        Owner = owner ?? string.Empty;
    }
}

/// <summary>Snapshot of common transform state; gameplay-specific state stays in its own components.</summary>
public readonly struct ClientEntityTransformState
{
    public readonly Vector3 Position;
    public readonly Quaternion Rotation;
    public readonly Vector3 Scale;

    public ClientEntityTransformState(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }
}

public interface IClientEntityRegistry
{
    IReadOnlyCollection<ClientEntityIdentity> Entities { get; }
    event System.Action<ClientEntityIdentity> EntityRegistered;
    event System.Action<ClientEntityIdentity> EntityUnregistered;
    bool TryGet(ClientEntityId id, out ClientEntityIdentity entity);
    bool TryGetDescriptor(ClientEntityId id, out ClientEntityDescriptor descriptor);
    bool TryGetTransformState(ClientEntityId id, out ClientEntityTransformState state);
    void Register(ClientEntityIdentity entity);
    void Unregister(ClientEntityIdentity entity);
    IReadOnlyList<ClientEntityIdentity> FindByKind(string kind);
    IReadOnlyList<ClientEntityIdentity> FindInRadius(Vector3 position, float radius, string kind = null);
    bool TryGetComponent<T>(ClientEntityId id, out T component) where T : Component;
    ClientEntityIdentity Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null);
    bool Despawn(ClientEntityId id);
}

/// <summary>Optional lifecycle callback for Unity components attached to a registered entity.</summary>
public interface IClientEntityLifecycle
{
    void OnEntityRegistered(ClientEntityIdentity identity);
    void OnEntityUnregistered(ClientEntityIdentity identity);
}

