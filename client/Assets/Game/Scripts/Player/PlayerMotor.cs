using System;
using UnityEngine;

public sealed class PlayerMotor : MonoBehaviour
{
    private const float WalkingStepIntervalSeconds = 0.4f;
    private World world;
    private PhysicsColider physicsBody;
    private Func<bool> isDead;
    private PlayerInputReader input;
    private PlayerPresentation presentation;
    private float horizontal, vertical, lastRunPress, lastAutoJump;
    private float autoJumpCooldown, autoJumpLookAhead;
    private bool allowFlight;
    private bool wasTouchControlsActive;
    private float stepDistance;
    private float stepStride;
    public bool IsSprinting { get; private set; }

    public void Initialize(World targetWorld, PlayerInputReader inputReader, Func<bool> dead, float width, float height, float gravity,
        float jumpForce, float walkSpeed, float sprintSpeed, float jumpCooldown, float rayDistance,
        bool flightAllowed)
    {
        world = targetWorld ?? throw new ArgumentNullException(nameof(targetWorld));
        input = inputReader ?? throw new ArgumentNullException(nameof(inputReader));
        presentation = GetComponent<PlayerPresentation>();
        isDead = dead ?? throw new ArgumentNullException(nameof(dead));
        autoJumpCooldown = Mathf.Max(0f, jumpCooldown);
        autoJumpLookAhead = Mathf.Max(width * 2f, rayDistance);
        allowFlight = flightAllowed;
        stepStride = Mathf.Max(0.1f, walkSpeed * WalkingStepIntervalSeconds);
        physicsBody = new PhysicsColider(transform, world, width, height, gravity, jumpForce, walkSpeed, sprintSpeed);
    }

    private void Update()
    {
        if (physicsBody == null || isDead()) return;
        horizontal = input.Horizontal; vertical = input.Vertical;
        if (input.TouchControlsActive)
        {
            if (!IsSprinting) SetSprint(true);
        }
        else
        {
            if (wasTouchControlsActive) SetSprint(false);
            if (input.ForwardPressed) { if (Time.time - lastRunPress <= .75f) SetSprint(true); else lastRunPress = Time.time; }
            if (input.ForwardReleased) SetSprint(false);
            if (input.SprintPressed) SetSprint(true);
            if (input.SprintReleased) SetSprint(false);
        }
        wasTouchControlsActive = input.TouchControlsActive;
        if (input.JumpHeld) physicsBody.Jump();
        if (transform.position.y < -5f && !world.IsOnlineWorld)
            transform.position = new Vector3(transform.position.x, 100f, transform.position.z);
    }

    private void FixedUpdate()
    {
        if (physicsBody == null) return;
        bool creativeFlight = DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeFlightActive;
        if (physicsBody.IsSpectatorMode != creativeFlight) physicsBody.SetSpectatorMode(creativeFlight);
        else if (allowFlight && input.ToggleFlightPressed) physicsBody.ToggleFlyMode();
        physicsBody.UpdateIgnoredColliders();
        if (!physicsBody.IsFlying() && !input.JumpHeld && Time.time - lastAutoJump >= autoJumpCooldown)
        {
            Vector3 moveDirection = transform.forward * vertical + transform.right * horizontal;
            if (physicsBody.TryRequestAutoJump(moveDirection, autoJumpLookAhead)) lastAutoJump = Time.time;
        }
        float fly = physicsBody.IsFlying() ? (input.JumpHeld ? 1f : input.DescendHeld ? -1f : 0f) : 0f;
        bool wasGrounded = physicsBody.IsGrounded();
        physicsBody.CalculateVelocity(horizontal, vertical, fly);
        Vector3 velocity = physicsBody._velocity;
        if (isDead()) velocity = new Vector3(0f, velocity.y, 0f);
        transform.Translate(velocity, Space.World);
        if (physicsBody.IsFlying() || isDead())
        {
            stepDistance = 0f;
            return;
        }
        bool grounded = physicsBody.IsGrounded();
        if (wasGrounded && !grounded && velocity.y > 0f)
            presentation?.PlayJump(GroundBlock());
        if (!grounded)
        {
            stepDistance = 0f;
            return;
        }
        stepDistance += new Vector2(velocity.x, velocity.z).magnitude;
        if (stepDistance >= stepStride)
        {
            stepDistance %= stepStride;
            presentation?.PlayStep(GroundBlock());
        }
    }

    private Items GroundBlock()
    {
        ushort voxel = world.GetVoxel(transform.position + Vector3.down * .12f);
        return (Items)VoxelUtils.GetBlockID(voxel);
    }

    public void AddImpulse(Vector3 direction, float force) => physicsBody?.AddImpulse(direction, force);

    public void ApplyAuthoritativePosition(Vector3 position)
    {
        transform.position = position;
        physicsBody?.NullForces();
    }

    private void SetSprint(bool value)
    {
        IsSprinting = value;
        physicsBody?.SetSprinting(value);
        if (Camera.main != null) Camera.main.fieldOfView = value ? 73f : 70f;
    }
}
