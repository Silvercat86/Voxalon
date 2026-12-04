using UnityEngine;

public sealed class Player : MonoBehaviour, IBlockInteractionContext, ILocalPlayerState
{
    public static Player Instance;
    [Header("World interaction")] public Material BlockOutlineMaterial;
    public Texture2D BlockOutlineTexture;
    public Texture2D[] BlockBreakTextures;
    public float Reach = 8f;
    [Header("Movement")] public float WalkSpeed = 3f;
    public float SprintSpeed = 6f;
    public float JumpForce = 8.4f;
    public float Gravity = -32f;
    public float PlayerWidth = .15f;
    public float PlayerHeight = 1.8f;
    public float autoJumpCooldown = .2f;
    public float autoRayDistance = 1.5f;
    [Header("Health presentation")] public int regenHP = 1;
    public AudioSource BlockAudioSource;
    public AudioSource PainAudioSource;
    public GameObject loadscreen;
    public GameObject fireImage;
    public GameObject adscreen;
    public GameObject globalloadscreen;
    public string attackerName;

    private PlayerMotor motor;
    private PlayerHealthController health;
    private PlayerPresentation presentation;
    private PlayerActionInput actionInput;
    private CombatController combat;
    private IEntitySource entitySource;
    private Inventory inventory;
    private BlockBreakController breakController;
    private float swingUntil;
    private float swingDuration = .32f;
    private int swingVersion;
    public PlayerInputReader InputReader { get; private set; }
    private bool initialized;

    public Vector3 Position => transform.position;
    public float Yaw => transform.eulerAngles.y;
    public float Pitch => Camera.main != null ? Camera.main.transform.eulerAngles.x : 0f;
    float IBlockInteractionContext.Reach => Reach;
    public bool IsSprinting => motor != null && motor.IsSprinting;
    public bool IsBreaking => InputReader?.GameplayEnabled == true && breakController != null && breakController.IsBreaking;
    public bool IsSwinging => InputReader?.GameplayEnabled == true && Time.unscaledTime < swingUntil;
    public float SwingDuration => swingDuration;
    public int SwingVersion => swingVersion;
    public bool IsDead => health != null && health.IsDead;
    public int Health => health != null ? health.Health : 20;
    public bool playerPickupCooldown => actionInput != null && actionInput.PickupCooldown;
    public bool ConsumeSelectedItem(Items expectedItem, int count = 1) => inventory != null && inventory.ConsumeSelectedItem(expectedItem, count);

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void Start()
    {
        if (!initialized) throw new System.InvalidOperationException("Player requires GameBootstrap initialization before Start");
    }

    public void Initialize(World world, Inventory inventory)
    {
        if (initialized) return;
        if (world == null) throw new System.ArgumentNullException(nameof(world));
        if (inventory == null) throw new System.ArgumentNullException(nameof(inventory));
        this.inventory = inventory;
        if (Camera.main == null) throw new System.InvalidOperationException("Player requires a main camera");
        initialized = true;
        Camera.main.farClipPlane = ClientCloudPlayerPrefs.GetInt("camdist", 6) * 10;
        presentation = GetOrAdd<PlayerPresentation>();
        InputReader = GetOrAdd<PlayerInputReader>();
        presentation.Initialize(BlockAudioSource, PainAudioSource, inventory);
        motor = GetOrAdd<PlayerMotor>();
        health = GetOrAdd<PlayerHealthController>();
        motor.Initialize(world, InputReader, () => health != null && health.IsDead, PlayerWidth, PlayerHeight, Gravity,
            JumpForce, WalkSpeed, SprintSpeed, autoJumpCooldown, autoRayDistance, flightAllowed: false);
        health.Initialize(inventory, motor, presentation, InputReader, Camera.main.transform, loadscreen, adscreen, globalloadscreen, regenHP);
        actionInput = GetOrAdd<PlayerActionInput>();
        combat = GetOrAdd<CombatController>();
        actionInput.Initialize(world, inventory, health, InputReader);
    }

    public void TakeDamage(int damage, Vector3 direction, DamageType type) => health?.TakeDamage(damage, direction, type);
    public void PlayBlockSound(Items block) => presentation?.PlayBlockSound(block);
    public void PlayBlockBreakSound(Items block) => presentation?.PlayBlockBreakSound(block);
    public void PlayBlockHitSound(Items block) => presentation?.PlayBlockHitSound(block);
    public void PlayChestSound() => presentation?.PlayChest();
    public void PlayDoorSound(bool opening) => presentation?.PlayDoor(opening);
    public void PlayPickupSound() => presentation?.PlayPickup();
    public void PlayAttackSound(bool hit)
    {
        if (hit) presentation?.PlayHit();
        else presentation?.PlaySwing();
    }
    public void couldaunpick() => actionInput?.ClearPickupCooldown();
    public void ConfigureCombat(ICombatActions actions, IEntityTargetResolver targets)
    {
        combat.Initialize(actions, targets, Mathf.Min(Reach, 4f));
        ConfigureEntitySource(actions as IEntitySource);
    }

    public void ConfigureBreakAnimation(BlockBreakController controller) => breakController = controller;
    public void TriggerSwing(float duration = .32f)
    {
        swingDuration = Mathf.Max(.05f, duration);
        swingUntil = Time.unscaledTime + swingDuration;
        unchecked { swingVersion++; }
    }

    private void ConfigureEntitySource(IEntitySource source)
    {
        if (entitySource == source) return;
        if (entitySource != null) entitySource.EntityPositionCorrected -= OnAuthoritativePosition;
        entitySource = source;
        health.ConfigureEntitySource(source);
        if (entitySource != null) entitySource.EntityPositionCorrected += OnAuthoritativePosition;
    }

    private void OnAuthoritativePosition(EntityPositionCorrectionEvent correction)
    {
        if (entitySource == null || correction.EntityId != entitySource.LocalEntityId) return;
        motor?.ApplyAuthoritativePosition(correction.Position.ToVector3());
    }

    private T GetOrAdd<T>() where T : Component
    {
        T component = GetComponent<T>();
        return component != null ? component : gameObject.AddComponent<T>();
    }

    private void OnDestroy()
    {
        if (entitySource != null) entitySource.EntityPositionCorrected -= OnAuthoritativePosition;
        if (Instance == this) Instance = null;
    }
}
