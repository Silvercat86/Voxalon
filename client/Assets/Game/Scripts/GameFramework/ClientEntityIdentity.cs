using UnityEngine;

/// <summary>Marks an object as a runtime entity and keeps its ID stable for its lifetime.</summary>
public sealed class ClientEntityIdentity : MonoBehaviour
{
    [SerializeField] private string kind = "entity";
    [SerializeField] private string owner;
    private static int nextRuntimeId;
    private IClientEntityRegistry registry;
    private ClientEntityId id;

    public ClientEntityId Id
    {
        get
        {
            if (!id.IsValid) id = new ClientEntityId(System.Threading.Interlocked.Increment(ref nextRuntimeId));
            return id;
        }
    }

    /// <summary>Game-defined category used for queries; it is not a persistence/network ID.</summary>
    public string Kind
    {
        get => string.IsNullOrWhiteSpace(kind) ? "entity" : kind.Trim();
        set => kind = string.IsNullOrWhiteSpace(value) ? "entity" : value.Trim();
    }

    /// <summary>Optional runtime owner label such as player, system, or world.</summary>
    public string Owner
    {
        get => owner ?? string.Empty;
        set => owner = value ?? string.Empty;
    }

    public ClientEntityDescriptor Describe() => new ClientEntityDescriptor(Id, Kind, Owner);

    public ClientEntityTransformState CaptureTransformState()
        => new ClientEntityTransformState(transform.position, transform.rotation, transform.lossyScale);

    internal void AttachRegistry(IClientEntityRegistry value)
    {
        if (registry == value) return;
        if (registry != null) registry.Unregister(this);
        registry = value;
    }

    internal void DetachRegistry(IClientEntityRegistry value)
    {
        if (registry == value) registry = null;
    }

    private void OnDestroy() => registry?.Unregister(this);
}
