using UnityEngine;

/// <summary>Selects interactable Unity entities with physics raycasts, not voxel DDA.</summary>
public sealed class PhysicsEntityInteractionModule : ClientGameModuleBehaviour, IClientGameTickOrder
{
    [SerializeField] private Transform actor;
    [SerializeField] private Transform viewTransform;
    [SerializeField, Min(0f)] private float reach = 3f;
    [SerializeField] private LayerMask targetLayers = ~0;

    private ICharacterControlSource controls;
    private IClientView clientView;
    private IClientEntityTargetResolver targetResolver;
    private IClientEntityInteractionService interactions;
    public int TickOrder => 100;

    public override void Initialize(ClientGameModuleContext context)
    {
        controls = context.Require<ICharacterControlSource>();
        targetResolver = context.Require<IClientEntityTargetResolver>();
        interactions = context.Require<IClientEntityInteractionService>();
        context.TryGet(out clientView);
        if (actor == null) actor = transform;
        if (viewTransform == null && clientView != null) viewTransform = clientView.AimTransform;
        if (viewTransform == null && Camera.main != null) viewTransform = Camera.main.transform;
        if (viewTransform == null) throw new System.InvalidOperationException("PhysicsEntityInteractionModule needs a view transform");
    }

    public override void Tick(float deltaSeconds)
    {
        if (controls == null || !controls.ReadCharacterIntent().InteractPressed) return;
        Ray ray = new Ray(viewTransform.position, viewTransform.forward);
        var query = new ClientEntityTargetQuery(ray, reach, targetLayers);
        if (!targetResolver.TryResolve(query, out ClientEntityTarget target)) return;
        ClientEntityIdentity identity = target.Entity;

        var request = new EntityInteractionRequest(actor, identity.Id, target.Point, target.Distance);
        interactions.TryExecute(request);
    }

    public override void StopModule()
    {
        controls = null;
        clientView = null;
        targetResolver = null;
        interactions = null;
    }
}
