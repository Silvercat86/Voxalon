using System.Collections;
using UnityEngine;

public sealed class PlayerHealthController : MonoBehaviour
{
    private Inventory inventory;
    private PlayerMotor motor;
    private PlayerPresentation presentation;
    private PlayerInputReader input;
    private Transform cameraTransform;
    private GameObject loadScreen, adScreen, globalLoadScreen;
    private float lastDamage, lastRegeneration;
    private int regeneration;
    private IEntitySource entitySource;
    private bool serverAuthoritative;
    private bool localInvulnerable;
    public void SetLocalInvulnerable(bool enabled) => localInvulnerable = enabled;
    public event System.Action<bool> DeathStateChanged;
    public int Health { get; private set; } = 20;
    public bool IsDead { get; private set; }

    public void Initialize(Inventory targetInventory, PlayerMotor targetMotor, PlayerPresentation targetPresentation,
        PlayerInputReader inputReader, Transform cameraView, GameObject loading, GameObject ad, GameObject globalLoading, int regenerationAmount)
    {
        inventory = targetInventory; motor = targetMotor; presentation = targetPresentation; input = inputReader; cameraTransform = cameraView;
        loadScreen = loading; adScreen = ad; globalLoadScreen = globalLoading; regeneration = regenerationAmount;
        serverAuthoritative = inventory != null && inventory.IsServerAuthoritative;
        StartCoroutine(InitializeAfterInventory());
    }

    private IEnumerator InitializeAfterInventory()
    {
        yield return null;
        inventory.checkarmor();
        if (entitySource is ILocalLifeActions localLife)
        {
            LocalLifeSnapshot snapshot = localLife.LocalLife;
            Health = HealthRules.ClampHealth(snapshot.Health, 20, 0);
            IsDead = !snapshot.IsAlive;
            if (IsDead)
            {
                input?.SetLifeReady(false);
                long remainingMilliseconds = snapshot.RespawnAtUnixMilliseconds -
                    System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                StartCoroutine(RequestLocalRespawn(localLife, Mathf.Max(0f, remainingMilliseconds / 1000f)));
            }
        }
        else Health = MaximumHealth;
        presentation.ShowHealth(Health, MaximumHealth);
        if (IsDead) DeathStateChanged?.Invoke(true);
    }

    private void Update()
    {
        IFoodActions food = entitySource as IFoodActions;
        float interval = food != null && food.Saturation > 0f ? 2f : 4f;
        if (!serverAuthoritative && !IsDead && Health > 0 && Health < MaximumHealth &&
            Time.time - lastDamage >= interval && Time.time - lastRegeneration >= interval)
        {
            if (food != null && food.Saturation > 0f)
                (entitySource as ILocalSaturationActions)?.TrySpendLocalSaturation(1f);
            Health = HealthRules.ClampHealth(Health + regeneration, 20, 0);
            lastRegeneration = Time.time;
            (entitySource as ILocalLifeActions)?.SetLocalHealth(Health);
            presentation.ShowHealth(Health, MaximumHealth);
        }
    }

    public void TakeDamage(int damage, Vector3 direction, DamageType type)
    {
        if (!serverAuthoritative && (localInvulnerable || DebugMenu.Instance != null && DebugMenu.Instance.IsCreativeModeActive)) return;
        if (IsDead || IsBlockingScreenActive() || type == DamageType.Physical && !HealthRules.IsDamageCooldownReady(Time.time, lastDamage, .5f)) return;
        int applied = HealthRules.AppliedDamage(damage, inventory.currentarmor, type);
        presentation.PlayPain(); Health = HealthRules.ClampHealth(Health - applied, 20, 0);
        motor.AddImpulse(direction, type == DamageType.Physical ? 8f : 1f);
        lastDamage = Time.time;
        lastRegeneration = Time.time;
        presentation.ShowHealth(Health, MaximumHealth);
        (entitySource as ILocalLifeActions)?.SetLocalHealth(Health);
        if (Health == 0) Die();
    }

    public void ConfigureEntitySource(IEntitySource source)
    {
        if (entitySource != null) { entitySource.EntityDamaged -= OnEntityDamaged; entitySource.EntityRespawned -= OnEntityRespawned; entitySource.EntityHealthChanged -= OnEntityHealthChanged; }
        entitySource = source;
        if (entitySource != null) { entitySource.EntityDamaged += OnEntityDamaged; entitySource.EntityRespawned += OnEntityRespawned; entitySource.EntityHealthChanged += OnEntityHealthChanged; }
    }

    private void OnEntityHealthChanged(EntityHealthEvent value)
    {
        if (entitySource == null || value.EntityId != entitySource.LocalEntityId || IsDead) return;
        Health = HealthRules.ClampHealth(value.Health, 20, 0);
        presentation.ShowHealth(Health, MaximumHealth);
    }

    private void OnEntityDamaged(EntityDamagedEvent damage)
    {
        if (entitySource == null || damage.TargetId != entitySource.LocalEntityId) return;
        Health = HealthRules.ClampHealth(damage.RemainingHealth, 20, 0);
        motor.AddImpulse(damage.Knockback.ToVector3(), 1f);
        presentation.PlayPain(); presentation.ShowHealth(Health, MaximumHealth);
        lastRegeneration = Time.time;
        if (Health == 0) Die();
    }
    private void OnEntityRespawned(EntityRespawnedEvent value)
    {
        if (entitySource == null || value.EntityId != entitySource.LocalEntityId) return;
        motor?.ApplyAuthoritativePosition(value.Position.ToVector3()); Health = value.Health; IsDead = false;
        input?.SetLifeReady(true); presentation.ShowHealth(Health, MaximumHealth);
        DeathStateChanged?.Invoke(false);
    }

    [ContextMenu("Die")]
    public void Die()
    {
        if (IsDead) return; IsDead = true; input?.SetLifeReady(false); presentation.PlayDeath();
        if (entitySource is ILocalLifeActions localLife)
        {
            localLife.ApplyLocalDeath(new Float3(transform.position.x, transform.position.y, transform.position.z));
            inventory.SaveInventory();
            StartCoroutine(RequestLocalRespawn(localLife, 3f));
        }
        if (cameraTransform != null) cameraTransform.Rotate(0f, 90f, 0f);
        if (UIController.Instance != null) UIController.Instance.CloseUI();
        DeathStateChanged?.Invoke(true);
    }

    private IEnumerator RequestLocalRespawn(ILocalLifeActions localLife, float delaySeconds)
    {
        yield return new WaitForSecondsRealtime(delaySeconds);
        localLife.RespawnLocal();
    }

    private int MaximumHealth => 20;
    private bool IsBlockingScreenActive() => loadScreen != null && loadScreen.activeSelf || adScreen != null && adScreen.activeSelf || globalLoadScreen != null && globalLoadScreen.activeSelf;
    private void OnDestroy()
    {
        if (entitySource == null) return;
        entitySource.EntityDamaged -= OnEntityDamaged; entitySource.EntityRespawned -= OnEntityRespawned; entitySource.EntityHealthChanged -= OnEntityHealthChanged;
    }
}
