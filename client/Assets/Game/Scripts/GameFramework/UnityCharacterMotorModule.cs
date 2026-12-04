using UnityEngine;

/// <summary>
/// A non-voxel motor for ordinary Unity collision geometry. It is deliberately
/// separate from PlayerMotor/PhysicsColider and can be placed in another game prefab.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public sealed class UnityCharacterMotorModule : ClientGameModuleBehaviour, ICharacterMotor, IClientGameTickOrder
{
    [SerializeField] private Transform viewTransform;
    [SerializeField, Min(0f)] private float walkSpeed = 4f;
    [SerializeField, Min(0f)] private float sprintSpeed = 6.5f;
    [SerializeField, Min(0f)] private float jumpHeight = 1.2f;
    [SerializeField] private float gravity = -24f;

    private CharacterController controller;
    private ICharacterControlSource controls;
    private IClientView clientView;
    private Vector3 verticalVelocity;
    private Vector3 externalVelocity;

    public Vector3 Position => transform.position;
    public Vector3 Velocity { get; private set; }
    public bool IsGrounded => controller != null && controller.isGrounded;
    public int TickOrder => 0;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<ICharacterMotor>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        controller = GetComponent<CharacterController>();
        controls = context.Require<ICharacterControlSource>();
        context.TryGet(out clientView);
        if (viewTransform == null && clientView != null) viewTransform = clientView.AimTransform;
        if (viewTransform == null && Camera.main != null) viewTransform = Camera.main.transform;
        if (viewTransform == null) throw new System.InvalidOperationException("UnityCharacterMotorModule needs a view transform");
    }

    public override void Tick(float deltaSeconds)
    {
        if (controls != null) Simulate(controls.ReadCharacterIntent(), deltaSeconds);
    }

    public void Simulate(CharacterControlIntent intent, float deltaSeconds)
    {
        if (controller == null || viewTransform == null || deltaSeconds <= 0f) return;

        Vector3 forward = Vector3.ProjectOnPlane(viewTransform.forward, Vector3.up).normalized;
        Vector3 right = Vector3.ProjectOnPlane(viewTransform.right, Vector3.up).normalized;
        Vector3 direction = forward * intent.Move.y + right * intent.Move.x;
        if (direction.sqrMagnitude > 1f) direction.Normalize();

        float gravityAcceleration = Mathf.Min(-0.01f, gravity);
        if (controller.isGrounded && verticalVelocity.y < 0f) verticalVelocity.y = -2f;
        if (intent.JumpPressed && controller.isGrounded)
            verticalVelocity.y = Mathf.Sqrt(Mathf.Max(0f, jumpHeight) * -2f * gravityAcceleration);
        verticalVelocity.y += gravityAcceleration * deltaSeconds;

        float speed = intent.SprintHeld ? sprintSpeed : walkSpeed;
        Vector3 frameVelocity = direction * speed + verticalVelocity + externalVelocity;
        CollisionFlags flags = controller.Move(frameVelocity * deltaSeconds);
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity.y > 0f) verticalVelocity.y = 0f;
        if ((flags & CollisionFlags.Below) != 0 && verticalVelocity.y < 0f) verticalVelocity.y = -2f;

        externalVelocity = Vector3.MoveTowards(externalVelocity, Vector3.zero, 10f * deltaSeconds);
        Velocity = direction * speed + verticalVelocity + externalVelocity;
    }

    public void AddImpulse(Vector3 impulse) => externalVelocity += impulse;

    public override void StopModule()
    {
        controls = null;
        clientView = null;
        controller = null;
    }
}
