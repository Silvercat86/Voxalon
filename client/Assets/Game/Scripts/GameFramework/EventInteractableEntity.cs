using UnityEngine;
using UnityEngine.Events;

/// <summary>Inspector-wirable interactable for doors, terminals, pickups and switches.</summary>
public sealed class EventInteractableEntity : InteractableEntityBehaviour, IClientEntityActionProvider
{
    [SerializeField] private bool oneShot;
    [SerializeField] private string actionId = "interact";
    [SerializeField] private string actionLabel = "Interact";
    [SerializeField] private UnityEvent onInteracted = new UnityEvent();
    private bool consumed;

    public UnityEvent OnInteracted => onInteracted;

    public override bool CanInteract(EntityInteractionRequest request) => !oneShot || !consumed;

    public System.Collections.Generic.IReadOnlyList<ClientEntityAction> GetActions(EntityInteractionRequest request)
        => CanInteract(request)
            ? new[] { new ClientEntityAction(actionId, actionLabel) }
            : System.Array.Empty<ClientEntityAction>();

    public bool ExecuteAction(EntityInteractionRequest request, string requestedActionId)
    {
        if (!string.Equals(actionId, requestedActionId, System.StringComparison.Ordinal) || !CanInteract(request))
            return false;
        Interact(request);
        return true;
    }

    public override void Interact(EntityInteractionRequest request)
    {
        if (!CanInteract(request)) return;
        if (oneShot) consumed = true;
        onInteracted?.Invoke();
    }
}
