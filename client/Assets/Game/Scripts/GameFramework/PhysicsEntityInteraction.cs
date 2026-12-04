using UnityEngine;

public readonly struct EntityInteractionRequest
{
    public readonly Transform Actor;
    public readonly ClientEntityId EntityId;
    public readonly Vector3 HitPoint;
    public readonly float Distance;

    public EntityInteractionRequest(Transform actor, ClientEntityId entityId, Vector3 hitPoint, float distance)
    {
        Actor = actor;
        EntityId = entityId;
        HitPoint = hitPoint;
        Distance = distance;
    }
}

public interface IInteractableEntity
{
    bool CanInteract(EntityInteractionRequest request);
    void Interact(EntityInteractionRequest request);
}

public readonly struct ClientEntityAction
{
    public readonly string Id;
    public readonly string Label;
    public ClientEntityAction(string id, string label)
    {
        Id = id ?? string.Empty;
        Label = label ?? string.Empty;
    }
}

/// <summary>Optional multi-action surface used by context menus, prompts, and pointer games.</summary>
public interface IClientEntityActionProvider
{
    System.Collections.Generic.IReadOnlyList<ClientEntityAction> GetActions(EntityInteractionRequest request);
    bool ExecuteAction(EntityInteractionRequest request, string actionId);
}

public interface IClientEntityInteractionService
{
    System.Collections.Generic.IReadOnlyList<ClientEntityAction> GetActions(EntityInteractionRequest request);
    bool TryExecute(EntityInteractionRequest request, string actionId = "interact");
}

/// <summary>Resolves available entity actions and executes them without owning input or selection.</summary>
public sealed class ClientEntityInteractionService : IClientEntityInteractionService
{
    private readonly IClientEntityRegistry entities;
    private readonly System.Collections.Generic.List<ClientEntityAction> actions =
        new System.Collections.Generic.List<ClientEntityAction>();

    public ClientEntityInteractionService(IClientEntityRegistry entities)
        => this.entities = entities ?? throw new System.ArgumentNullException(nameof(entities));

    public System.Collections.Generic.IReadOnlyList<ClientEntityAction> GetActions(EntityInteractionRequest request)
    {
        actions.Clear();
        if (!entities.TryGet(request.EntityId, out ClientEntityIdentity entity) || entity == null) return actions;
        MonoBehaviour[] components = entity.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] is IClientEntityActionProvider provider)
            {
                System.Collections.Generic.IReadOnlyList<ClientEntityAction> offered = provider.GetActions(request);
                if (offered == null) continue;
                for (int j = 0; j < offered.Count; j++)
                    if (!string.IsNullOrWhiteSpace(offered[j].Id)) actions.Add(offered[j]);
            }
            else if (components[i] is IInteractableEntity interactable && interactable.CanInteract(request))
                actions.Add(new ClientEntityAction("interact", "Interact"));
        }
        return actions.ToArray();
    }

    public bool TryExecute(EntityInteractionRequest request, string actionId = "interact")
    {
        if (string.IsNullOrWhiteSpace(actionId) || !entities.TryGet(request.EntityId, out ClientEntityIdentity entity) ||
            entity == null) return false;
        MonoBehaviour[] components = entity.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] is IClientEntityActionProvider provider &&
                provider.ExecuteAction(request, actionId)) return true;
            if (actionId == "interact" && components[i] is IInteractableEntity interactable &&
                interactable.CanInteract(request))
            {
                interactable.Interact(request);
                return true;
            }
        }
        return false;
    }
}

/// <summary>Small reusable base for doors, switches, pickups, terminals and NPC triggers.</summary>
public abstract class InteractableEntityBehaviour : MonoBehaviour, IInteractableEntity
{
    public abstract bool CanInteract(EntityInteractionRequest request);
    public abstract void Interact(EntityInteractionRequest request);
}
