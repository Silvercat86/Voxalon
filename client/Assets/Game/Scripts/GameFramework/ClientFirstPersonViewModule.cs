using UnityEngine;

public interface IClientView
{
    Transform AimTransform { get; }
}

/// <summary>
/// Optional first-person camera rig for non-voxel games. The yaw root usually is the
/// character root; the pitch root is a camera pivot below it.
/// </summary>
public sealed class ClientFirstPersonViewModule : ClientGameModuleBehaviour, IClientView, IClientGameTickOrder
{
    [SerializeField] private Transform yawRoot;
    [SerializeField] private Transform pitchRoot;
    [SerializeField] private Transform aimTransform;
    [SerializeField, Min(0f)] private float sensitivity = 2f;
    [SerializeField] private float minimumPitch = -85f;
    [SerializeField] private float maximumPitch = 85f;
    [SerializeField] private bool requireLockedCursor = true;

    private ICharacterControlSource controls;
    private IClientGameUiService ui;
    private IClientGameInputService input;
    private float pitch;
    private float userSensitivity = 1f;

    public Transform AimTransform => aimTransform != null ? aimTransform : pitchRoot;
    public int TickOrder => -100;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<IClientView>(this);

    public override void Initialize(ClientGameModuleContext context)
    {
        controls = context.Require<ICharacterControlSource>();
        ui = context.Require<IClientGameUiService>();
        input = context.Require<IClientGameInputService>();
        if (yawRoot == null) yawRoot = transform;
        if (pitchRoot == null) throw new System.InvalidOperationException("ClientFirstPersonViewModule needs a pitch root");
        if (aimTransform == null) aimTransform = pitchRoot;
        pitch = NormalizeAngle(pitchRoot.localEulerAngles.x);
    }

    public override void Tick(float deltaSeconds)
    {
        if (controls == null || deltaSeconds <= 0f) return;
        if (requireLockedCursor && input != null && !input.HasTouchscreen &&
            Cursor.lockState != CursorLockMode.Locked && input.WasPressedThisFrame("Gameplay/Primary"))
            ui?.SetCursor(CursorLockMode.Locked, false);
        Vector2 look = controls.ReadCharacterIntent().Look * (sensitivity * userSensitivity);
        yawRoot.Rotate(Vector3.up, look.x, Space.World);
        pitch = Mathf.Clamp(pitch - look.y, minimumPitch, maximumPitch);
        pitchRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    public override void StartModule()
    {
        ApplyUserSensitivity(ProductSettings.Sensitivity);
        ProductSettings.SensitivityChanged += ApplyUserSensitivity;
        if (requireLockedCursor && input != null && !input.HasTouchscreen)
            ui?.SetCursor(CursorLockMode.Locked, false);
    }

    private void ApplyUserSensitivity(float value)
        => userSensitivity = Mathf.Max(.01f, value / 8f);

    private static float NormalizeAngle(float angle)
        => angle > 180f ? angle - 360f : angle;

    public override void StopModule()
    {
        ProductSettings.SensitivityChanged -= ApplyUserSensitivity;
        controls = null;
        ui = null;
        input = null;
    }
}
