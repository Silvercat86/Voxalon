using UnityEngine;

/// <summary>Follow camera for top-down games; gameplay and aiming use its center ray.</summary>
public sealed class ClientTopDownViewModule : ClientGameModuleBehaviour, IClientView, IClientGameTickOrder
{
    [SerializeField] private Transform target;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private Vector3 worldOffset = new Vector3(0f, 12f, -8f);
    [SerializeField] private Vector3 lookAtOffset = new Vector3(0f, 1f, 0f);
    [SerializeField, Min(0f)] private float followSharpness = 10f;
    [SerializeField] private bool usePerspective = true;

    public Transform AimTransform => cameraTransform;
    public int TickOrder => 1000;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<IClientView>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        if (target == null) throw new System.InvalidOperationException("ClientTopDownViewModule needs a target");
        if (cameraTransform == null) cameraTransform = Camera.main != null ? Camera.main.transform : null;
        if (cameraTransform == null) throw new System.InvalidOperationException("ClientTopDownViewModule needs a camera");

        Camera camera = cameraTransform.GetComponent<Camera>();
        if (camera != null) camera.orthographic = !usePerspective;
        cameraTransform.position = target.position + worldOffset;
        cameraTransform.LookAt(target.position + lookAtOffset, Vector3.up);
    }

    public override void Tick(float deltaSeconds)
    {
        if (target == null || cameraTransform == null || deltaSeconds <= 0f) return;
        Vector3 desired = target.position + worldOffset;
        float blend = 1f - Mathf.Exp(-followSharpness * deltaSeconds);
        cameraTransform.position = Vector3.Lerp(cameraTransform.position, desired, blend);
        cameraTransform.LookAt(target.position + lookAtOffset, Vector3.up);
    }

    public override void StopModule()
    {
        target = null;
        cameraTransform = null;
    }
}
