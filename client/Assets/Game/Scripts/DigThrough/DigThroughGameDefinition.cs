#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using UnityEngine;

[CreateAssetMenu(fileName = "DigThrough", menuName = "Voxalon/Games/Dig Through")]
public sealed class DigThroughGameDefinition : GameModeDefinition
{
    public override string DisplayName => "Dig Through";
    // V1 keeps Dig Through's local world separate from the earlier scaffold terrain.
    public override string LocalSaveNamespace => "DigThroughV1";
    public override bool UsesSharedSurvivalGameplay => false;
    public override string ControlsHint(bool touchControls, bool gestures) => touchControls
        ? GameLocalization.Select(
            "Джойстик — движение · свайп — обзор · удержание — копать\nСпособность и улучшения — кнопки экрана · к следующей стене — идти вперёд",
            "Joystick — move · swipe — look · hold — mine\nAbility and upgrades — on-screen buttons · walk forward to the next wall")
        : GameLocalization.Select(
            "WASD — движение · мышь — обзор · пробел — прыжок\nЛКМ — копать · ПКМ — способность · U — улучшения · идти вперёд — следующая стена · Tab — настройки",
            "WASD — move · mouse — look · Space — jump\nLeft click — mine · right click — ability · U — upgrades · walk forward to the next wall · Tab — settings");
    public override GameModeRuntime CreateRuntime() => new DigThroughGameRuntime();
}
#endif
