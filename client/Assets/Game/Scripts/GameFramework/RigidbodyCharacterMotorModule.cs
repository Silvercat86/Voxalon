using UnityEngine;

/// <summary>Fixed-step character motor that lets Unity Rigidbody resolve geometry contacts.</summary>
[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public sealed class RigidbodyCharacterMotorModule : ClientGameModuleBehaviour,
    ICharacterMotor, IClientGameFixedModule, IClientGameFixedTickOrder
{
    [SerializeField] private Transform movementReference;
    [SerializeField] private Transform groundCheck;
    [SerializeField, Min(0f)] private float moveSpeed = 5f;
    [SerializeField, Min(0f)] private float sprintMultiplier = 1.5f;
    [SerializeField, Min(0f)] private float acceleration = 30f;
    [SerializeField, Min(0f)] private float jumpVelocity = 5f;
    [SerializeField, Min(0f)] private float groundCheckRadius = .2f;
    [SerializeField] private LayerMask groundLayers = ~0;

    private Rigidbody body;
    private CapsuleCollider capsule;
    private ICharacterControlSource controls;
    private CharacterControlIntent frameIntent;
    private bool jumpPending;
    private bool grounded;
    private readonly Collider[] groundHits = new Collider[16];

    public Vector3 Position => body != null ? body.position : transform.position;
    public Vector3 Velocity => body != null ? body.linearVelocity : Vector3.zero;
    public bool IsGrounded => grounded;
    public int FixedTickOrder => 0;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<ICharacterMotor>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        body = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
        controls = context.Require<ICharacterControlSource>();
        body.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        if (movementReference == null) movementReference = transform;
    }

    public override void Tick(float deltaSeconds)
    {
        if (controls == null) return;
        frameIntent = controls.ReadCharacterIntent();
        jumpPending |= frameIntent.JumpPressed;
    }

    public void FixedTick(float fixedDeltaSeconds)
    {
        if (body == null || fixedDeltaSeconds <= 0f) return;
        Vector3 groundPosition = groundCheck != null
            ? groundCheck.position
            : transform.TransformPoint(capsule.center) - transform.up * Mathf.Max(0f, capsule.height * .5f - capsule.radius);
        int hitCount = Physics.OverlapSphereNonAlloc(groundPosition, groundCheckRadius, groundHits,
            groundLayers, QueryTriggerInteraction.Ignore);
        grounded = false;
        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = groundHits[i];
            groundHits[i] = null;
            if (hit == null || hit.attachedRigidbody == body || hit.transform.IsChildOf(transform)) continue;
            grounded = true;
            break;
        }

        Vector2 move = Vector2.ClampMagnitude(frameIntent.Move, 1f);
        Vector3 forward = Vector3.ProjectOnPlane(movementReference.forward, Vector3.up).normalized;
        Vector3 right = Vector3.ProjectOnPlane(movementReference.right, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
        if (right.sqrMagnitude < .001f) right = Vector3.right;
        Vector3 desired = forward * move.y + right * move.x;
        if (desired.sqrMagnitude > 1f) desired.Normalize();

        Vector3 velocity = body.linearVelocity;
        Vector3 horizontal = new Vector3(velocity.x, 0f, velocity.z);
        float speed = moveSpeed * (frameIntent.SprintHeld ? sprintMultiplier : 1f);
        Vector3 nextHorizontal = Vector3.MoveTowards(horizontal, desired * speed, acceleration * fixedDeltaSeconds);
        float vertical = velocity.y;
        if (jumpPending && grounded) vertical = jumpVelocity;
        jumpPending = false;
        body.linearVelocity = new Vector3(nextHorizontal.x, vertical, nextHorizontal.z);
    }

    public void Simulate(CharacterControlIntent intent, float deltaSeconds)
    {
        frameIntent = intent;
        jumpPending |= intent.JumpPressed;
        if (deltaSeconds > 0f) FixedTick(deltaSeconds);
    }

    public void AddImpulse(Vector3 impulse)
    {
        if (body != null) body.AddForce(impulse, ForceMode.Impulse);
    }

    public override void StopModule()
    {
        controls = null;
        frameIntent = default;
        jumpPending = grounded = false;
        body = null;
        capsule = null;
    }
}
