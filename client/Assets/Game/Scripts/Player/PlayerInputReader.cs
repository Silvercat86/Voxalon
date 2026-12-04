using UnityEngine;
using UnityEngine.EventSystems;

[DefaultExecutionOrder(-500)]
public sealed class PlayerInputReader : MonoBehaviour, IClientGameModule, ICharacterControlSource, IClientGameInputGate
{
    public float Horizontal { get; private set; }
    public float Vertical { get; private set; }
    public bool JumpHeld { get; private set; }
    public bool JumpPressed { get; private set; }
    public bool DescendHeld { get; private set; }
    public bool SprintPressed { get; private set; }
    public bool SprintReleased { get; private set; }
    public bool ForwardPressed { get; private set; }
    public bool ForwardReleased { get; private set; }
    public bool ToggleFlightPressed { get; private set; }
    public bool DropPressed { get; private set; }
    public bool DropAllHeld { get; private set; }
    public bool PrimaryPressed { get; private set; }
    public bool PrimaryHeld { get; private set; }
    public bool PrimaryReleased { get; private set; }
    public bool SecondaryPressed { get; private set; }
    public bool SecondaryHeld { get; private set; }
    public bool SecondaryReleased { get; private set; }
    public bool PointerBlocked { get; private set; }
    // These are intentionally separate gates. A UI panel is allowed to restore the
    // player's requested input state, but it must never make an online player
    // controllable before their authoritative snapshot is ready.
    public bool GameplayEnabled => GameplayInputGate.IsEnabled(gameplayRequested, sessionReady, platformPaused) && lifeReady;
    public bool GameplayInputEnabled => GameplayEnabled;
    public bool MobilePrimaryHeld => mobilePrimaryHeld;
    public bool TouchControlsActive { get; private set; }
    private Vector2 mobileMove;
    private bool mobilePrimaryHeld;
    private bool mobilePrimaryPressed;
    private bool mobilePrimaryReleased;
    private bool mobileSecondaryPressed;
    private bool mobileJumpHeld;
    private bool mobileJumpPressed;
    private bool mobileInteractPressed;
    private Vector2 mobileLook;
    private CharacterControlIntent characterIntent;
    private bool gameplayRequested = true;
    private bool sessionReady = true;
    private bool platformPaused;
    private bool lifeReady = true;

    public void SetGameplayEnabled(bool enabled)
    {
        gameplayRequested = enabled;
        if (!enabled) ClearContinuousInput();
    }

    public void SetSessionReady(bool ready)
    {
        sessionReady = ready;
        if (!ready) ClearContinuousInput();
    }

    public void SetLifeReady(bool ready)
    {
        lifeReady = ready;
        if (!ready) ClearContinuousInput();
    }

    // A platform pause must not be undone by a UI panel closing while an ad or browser
    // lifecycle interruption is still active.
    public void SetPlatformPaused(bool paused)
    {
        platformPaused = paused;
        if (paused) ClearContinuousInput();
    }

    private void Update()
    {
        PointerBlocked = IsPointerOverUi();
        if (!GameplayEnabled) { ClearContinuousInput(); return; }
        Horizontal = Mathf.Clamp(Input.GetAxis("Horizontal") + mobileMove.x, -1f, 1f);
        Vertical = Mathf.Clamp(Input.GetAxis("Vertical") + mobileMove.y, -1f, 1f);
        JumpHeld = Input.GetKey(KeyCode.Space) || mobileJumpHeld;
        JumpPressed = Input.GetKeyDown(KeyCode.Space) || mobileJumpPressed;
        DescendHeld = Input.GetKey(KeyCode.C);
        SprintPressed = Input.GetKeyDown(KeyCode.LeftShift); SprintReleased = Input.GetKeyUp(KeyCode.LeftShift);
        ForwardPressed = Input.GetKeyDown(KeyCode.W); ForwardReleased = Input.GetKeyUp(KeyCode.W);
        ToggleFlightPressed = Input.GetKeyDown(KeyCode.F); DropPressed = Input.GetKeyDown(KeyCode.Q);
        DropAllHeld = Input.GetKey(KeyCode.LeftControl);
        PrimaryPressed = Input.GetMouseButtonDown(0) || mobilePrimaryPressed;
        PrimaryHeld = Input.GetMouseButton(0) || mobilePrimaryHeld;
        PrimaryReleased = Input.GetMouseButtonUp(0) || mobilePrimaryReleased;
        SecondaryPressed = Input.GetMouseButtonDown(1) || mobileSecondaryPressed;
        SecondaryHeld = Input.GetMouseButton(1);
        SecondaryReleased = Input.GetMouseButtonUp(1);
        Vector2 move = new Vector2(Horizontal, Vertical);
        Vector2 look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) + mobileLook;
        bool sprint = Input.GetKey(KeyCode.LeftShift);
        bool interact = Input.GetKeyDown(KeyCode.E) || mobileInteractPressed || mobileSecondaryPressed;
        characterIntent = new CharacterControlIntent(move, look, JumpPressed, sprint, interact);
        mobilePrimaryPressed = mobilePrimaryReleased = mobileSecondaryPressed = false;
        mobileJumpPressed = mobileInteractPressed = false;
        mobileLook = Vector2.zero;
    }

    private static bool IsPointerOverUi()
    {
        if (Input.touchCount > 0) return true;
        EventSystem events = EventSystem.current;
        return events != null && events.IsPointerOverGameObject();
    }

    public void SetMobileMove(Vector2 value) => mobileMove = Vector2.ClampMagnitude(value, 1f);
    public void SetTouchControlsActive(bool active) => TouchControlsActive = active;
    public void SetMobilePrimaryHeld(bool held)
    {
        if (held && !mobilePrimaryHeld) mobilePrimaryPressed = true;
        if (!held && mobilePrimaryHeld) mobilePrimaryReleased = true;
        mobilePrimaryHeld = held;
    }
    public void TriggerMobileSecondary() => mobileSecondaryPressed = true;
    public void SetMobileJumpHeld(bool held)
    {
        if (held && !mobileJumpHeld) mobileJumpPressed = true;
        mobileJumpHeld = held;
    }

    public void TriggerMobileInteract() => mobileInteractPressed = true;
    public void SetMobileLook(Vector2 delta) => mobileLook += delta;

    public CharacterControlIntent ReadCharacterIntent()
    {
        return GameplayEnabled ? characterIntent : default;
    }

    public void Configure(ClientGameModuleBuilder builder)
    {
        builder.Register<ICharacterControlSource>(this);
        builder.Register<IClientGameInputGate>(this);
    }

    public void SetGameplayInputEnabled(bool enabled) => SetGameplayEnabled(enabled);

    public void ClearMobileInput()
    {
        mobileMove = Vector2.zero;
        if (mobilePrimaryHeld) mobilePrimaryReleased = true;
        mobilePrimaryHeld = mobilePrimaryPressed = mobileSecondaryPressed = mobileJumpHeld = false;
        mobileJumpPressed = mobileInteractPressed = false;
        mobileLook = Vector2.zero;
        characterIntent = default;
    }

    private void ClearContinuousInput()
    {
        Horizontal = Vertical = 0f; mobileMove = Vector2.zero;
        JumpHeld = JumpPressed = DescendHeld = PrimaryHeld = mobilePrimaryHeld = mobileJumpHeld = false;
        SprintPressed = SprintReleased = ForwardPressed = ForwardReleased = ToggleFlightPressed = false;
        DropPressed = PrimaryPressed = PrimaryReleased = SecondaryPressed = SecondaryReleased = false;
        SecondaryHeld = false;
        mobileJumpPressed = mobileInteractPressed = false;
        mobileLook = Vector2.zero;
        characterIntent = default;
    }

    public void Initialize(ClientGameModuleContext context) { }
    public void StartModule() { }
    public void Tick(float deltaSeconds) { }
    public void StopModule() => ClearMobileInput();
}

/// <summary>Pure composition rule used by the input and bootstrap transition tests.</summary>
public static class GameplayInputGate
{
    public static bool IsEnabled(bool requestedByUi, bool sessionReady, bool platformPaused) =>
        requestedByUi && sessionReady && !platformPaused;
}
