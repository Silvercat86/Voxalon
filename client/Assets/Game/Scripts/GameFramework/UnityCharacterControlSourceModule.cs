using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Adapts product actions to the character-specific motor contract. The product's
/// action profile owns device bindings; this module only maps semantic actions.
/// </summary>
public sealed class UnityCharacterControlSourceModule : ClientGameModuleBehaviour, ICharacterControlSource,
    IClientGameTickOrder
{
    [Header("Action paths")]
    [SerializeField] private string moveAction = "Gameplay/Move";
    [SerializeField] private string lookAction = "Gameplay/Look";
    [SerializeField] private string jumpAction = "Gameplay/Jump";
    [SerializeField] private string sprintAction = "Gameplay/Sprint";
    [SerializeField] private string interactAction = "Gameplay/Interact";
    [SerializeField] private bool requireLockedCursorForLook = true;
    [SerializeField] private bool ignorePointerOverUi = true;

    private IClientGameInputService input;
    private CharacterControlIntent frameIntent;
    public int TickOrder => -200;

    public override void Configure(ClientGameModuleBuilder builder)
        => builder.Register<ICharacterControlSource>(this);

    public override void Initialize(ClientGameModuleContext context)
        => input = context.Require<IClientGameInputService>();

    public override void Tick(float deltaSeconds)
    {
        if (input == null || !input.GameplayEnabled)
        {
            frameIntent = default;
            return;
        }

        bool pointerOverUi = ignorePointerOverUi && EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject();
        bool virtualLook = input.HasVirtualInput(lookAction);
        bool allowLook = (!pointerOverUi || virtualLook) &&
            (!requireLockedCursorForLook || Cursor.lockState == CursorLockMode.Locked || virtualLook);
        Vector2 move = input.ReadVector2(moveAction);
        Vector2 look = allowLook ? input.ReadVector2(lookAction) : Vector2.zero;
        frameIntent = new CharacterControlIntent(
            move,
            look,
            input.WasPressedThisFrame(jumpAction),
            input.IsPressed(sprintAction),
            !pointerOverUi && input.WasPressedThisFrame(interactAction));
    }

    public CharacterControlIntent ReadCharacterIntent() => input != null && input.GameplayEnabled
        ? frameIntent
        : default;

    public override void StopModule()
    {
        frameIntent = default;
        input = null;
    }
}
