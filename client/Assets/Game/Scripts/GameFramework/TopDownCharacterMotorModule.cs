using UnityEngine;

/// <summary>World-plane CharacterController motor for top-down or fixed-camera games.</summary>
[RequireComponent(typeof(CharacterController))]
public sealed class TopDownCharacterMotorModule : ClientGameModuleBehaviour, ICharacterMotor, IClientGameTickOrder
{
    [SerializeField, Min(0f)] private float moveSpeed = 5f;
    [SerializeField, Min(0f)] private float sprintSpeed = 7f;
    [SerializeField, Min(0f)] private float jumpHeight = 0f;
    [SerializeField] private float gravity = -24f;

    private CharacterController controller;
    private ICharacterControlSource controls;
    private float verticalVelocity;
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
    }

    public override void Tick(float deltaSeconds)
    {
        if (controller == null || controls == null || deltaSeconds <= 0f) return;
        Simulate(controls.ReadCharacterIntent(), deltaSeconds);
    }

    public void Simulate(CharacterControlIntent intent, float deltaSeconds)
    {
        if (controller == null || deltaSeconds <= 0f) return;
        Vector3 direction = new Vector3(intent.Move.x, 0f, intent.Move.y);
        if (direction.sqrMagnitude > 1f) direction.Normalize();

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        if (jumpHeight > 0f && intent.JumpPressed && controller.isGrounded)
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * Mathf.Min(-.01f, gravity));
        verticalVelocity += Mathf.Min(-.01f, gravity) * deltaSeconds;

        float speed = intent.SprintHeld ? sprintSpeed : moveSpeed;
        Vector3 velocity = direction * speed + Vector3.up * verticalVelocity + externalVelocity;
        CollisionFlags flags = controller.Move(velocity * deltaSeconds);
        if ((flags & CollisionFlags.Below) != 0 && verticalVelocity < 0f) verticalVelocity = -2f;
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
        externalVelocity = Vector3.MoveTowards(externalVelocity, Vector3.zero, 10f * deltaSeconds);
        Velocity = direction * speed + Vector3.up * verticalVelocity + externalVelocity;
    }

    public void AddImpulse(Vector3 impulse) => externalVelocity += impulse;

    public override void StopModule()
    {
        controller = null;
        controls = null;
        verticalVelocity = 0f;
        externalVelocity = Vector3.zero;
        Velocity = Vector3.zero;
    }
}
