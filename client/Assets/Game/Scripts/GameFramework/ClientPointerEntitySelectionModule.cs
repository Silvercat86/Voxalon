using System;
using UnityEngine;
using UnityEngine.EventSystems;

public interface IClientEntitySelection
{
    ClientEntityIdentity CurrentSelection { get; }
    event Action<ClientEntityIdentity> SelectionChanged;
}

/// <summary>Mouse/pointer selection for games that do not use a character control source.</summary>
public sealed class ClientPointerEntitySelectionModule : ClientGameModuleBehaviour, IClientGameTickOrder,
    IClientEntitySelection
{
    [SerializeField] private Camera selectionCamera;
    [SerializeField, Min(0f)] private float maxDistance = 500f;
    [SerializeField] private LayerMask targetLayers = ~0;
    [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore;

    private IClientGameInputService input;
    private IClientEntityRegistry entities;
    private IClientEntityTargetResolver targetResolver;
    private ClientEntityIdentity currentSelection;

    public int TickOrder => 200;
    public ClientEntityIdentity CurrentSelection => currentSelection;
    public event Action<ClientEntityIdentity> SelectionChanged;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<IClientEntitySelection>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        input = context.Require<IClientGameInputService>();
        entities = context.Require<IClientEntityRegistry>();
        targetResolver = context.Require<IClientEntityTargetResolver>();
        if (selectionCamera == null) selectionCamera = GetComponentInChildren<Camera>(true);
        if (selectionCamera == null) selectionCamera = Camera.main;
        if (selectionCamera == null)
            throw new InvalidOperationException("ClientPointerEntitySelectionModule needs a selection camera");
    }

    public override void Tick(float deltaSeconds)
    {
        if (input == null || !input.WasPressedThisFrame("Gameplay/Select")) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

        Vector2 pointer = input.ReadVector2("UI/Point");
        Ray ray = selectionCamera.ScreenPointToRay(pointer);
        var query = new ClientEntityTargetQuery(ray, maxDistance, targetLayers, triggerInteraction);
        ClientEntityIdentity selected = targetResolver.TryResolve(query, out ClientEntityTarget target)
            ? target.Entity : null;
        SetSelection(selected);
    }

    public override void StartModule()
    {
        if (entities != null) entities.EntityUnregistered += OnEntityUnregistered;
    }

    private void OnEntityUnregistered(ClientEntityIdentity entity)
    {
        if (currentSelection == entity) SetSelection(null);
    }

    private void SetSelection(ClientEntityIdentity value)
    {
        if (currentSelection == value) return;
        currentSelection = value;
        Action<ClientEntityIdentity> listeners = SelectionChanged;
        if (listeners == null) return;
        foreach (Action<ClientEntityIdentity> listener in listeners.GetInvocationList())
        {
            try { listener(value); }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }
    }

    public override void StopModule()
    {
        SetSelection(null);
        if (entities != null) entities.EntityUnregistered -= OnEntityUnregistered;
        SelectionChanged = null;
        input = null;
        entities = null;
        targetResolver = null;
        selectionCamera = null;
    }
}
