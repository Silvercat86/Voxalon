#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Dig Through's local primitives live in the shared gameplay HUD.</summary>
public sealed class DigThroughHud : MonoBehaviour
{
    private const string ShopInputOwner = "dig-through-upgrades";
    private DigThroughGameRuntime game;
    private PlayerInputReader input;
    private UiInputCoordinator inputCoordinator;
    private HudHost hud;
    private RectTransform statusPanel;
    private RectTransform shopPanel;
    private TMP_Text status;
    private TMP_Text damageLabel;
    private TMP_Text speedLabel;
    private TMP_Text abilityLabel;
    private TMP_Text rewardLabel;
    private Button abilityButton;
    private Button shopButton;
    private bool shopOpen;
    private float nextRefresh;
    private float rewardUntil;

    public void Initialize(DigThroughGameRuntime runtime, PlayerInputReader reader, HudHost hud,
        UiInputCoordinator coordinator)
    {
        game = runtime;
        input = reader;
        this.hud = hud;
        inputCoordinator = coordinator;
        RectTransform root = hud.CanvasRoot;

        statusPanel = hud.AddLocalPanel(root, "DigThroughWallStatus", 16f, 16f,
            540f, 178f, "top_left", "top_left", new Color(.07f, .09f, .12f, .86f));
        status = hud.AddLocalText(statusPanel, "Status", 10f, 8f, 520f, 164f,
            "top_left", "top_left", 27f, TextAlignmentOptions.TopLeft);

        shopButton = hud.AddLocalButton("top_right_actions", "DigThroughUpgrades", "Улучшения", null,
            ToggleShop, 10, 1000, HudHost.StandardActionButtonSize, "U");

        rewardLabel = hud.AddLocalText(root, "DigThroughCoinReward", 0f, 92f,
            220f, 58f, "center", "center", 38f);
        rewardLabel.color = new Color(1f, .87f, .35f, 1f);
        rewardLabel.gameObject.SetActive(false);

        shopPanel = hud.AddLocalPanel(root, "DigThroughUpgradePanel", 0f, 0f,
            560f, 440f, "center", "center", new Color(.07f, .09f, .12f, .96f));
        TMP_Text title = hud.AddLocalText(shopPanel, "Title", 0f, -176f,
            520f, 55f, "center", "center", 36f);
        title.text = "Улучшения кирки";

        Button damageButton = hud.AddLocalScreenButton(shopPanel, "DamageUpgrade",
            () => { game.BuyDamage(); Refresh(); }, "Урон", 0f, -100f,
            500f, 76f, "center", "center");
        damageLabel = damageButton.GetComponentInChildren<TMP_Text>();
        Button speedButton = hud.AddLocalScreenButton(shopPanel, "SpeedUpgrade",
            () => { game.BuySpeed(); Refresh(); }, "Скорость", 0f, -10f,
            500f, 76f, "center", "center");
        speedLabel = speedButton.GetComponentInChildren<TMP_Text>();
        abilityButton = hud.AddLocalScreenButton(shopPanel, "AbilityUpgrade",
            () => { game.BuyAbility(); Refresh(); }, "Способность", 0f, 80f,
            500f, 76f, "center", "center");
        abilityLabel = abilityButton.GetComponentInChildren<TMP_Text>();
        hud.AddLocalScreenButton(shopPanel, "CloseUpgrades", ToggleShop,
            "Закрыть", 0f, 165f, 240f, 56f, "center", "center", "U");
        shopPanel.gameObject.SetActive(false);
        MinecraftButtonFactory.PlatformModeChanged += Refresh;
        Refresh();
    }

    private void Update()
    {
        if (game == null) return;
        if (Input.GetKeyDown(KeyCode.U) &&
            (shopOpen || input.GameplayEnabled && !inputCoordinator.IsBlocked)) ToggleShop();
        if (shopOpen && Input.GetKeyDown(KeyCode.Escape)) ToggleShop();
        if (rewardLabel != null && rewardLabel.gameObject.activeSelf && Time.unscaledTime >= rewardUntil)
            rewardLabel.gameObject.SetActive(false);
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + .15f;
            Refresh();
        }
    }

    public void Refresh()
    {
        if (game == null || status == null) return;
        DigThroughProgress progress = game.Progress;
        DigThroughWall wall = game.CurrentWall;
        bool touchControls = MinecraftButtonFactory.MatchesPlatform("mobile");
        string abilityControl = touchControls
            ? "Способность" : "ПКМ";
        status.text = progress.completed
            ? "DIG THROUGH — ПРОЙДЕНО!\nВсе три стены пройдены"
            : $"СТЕНА {progress.wall + 1}/3: {wall.Name}\n" +
              $"Прогресс: {game.Depth * 100f:0}%    Монеты: {progress.coins}\n" +
              $"{wall.Tool}   Урон: {game.Damage}   Скорость: {progress.speedLevel + 1}" +
              (game.InShopGap ? (touchControls ? "\nМАГАЗИН — улучшения" :
                  "\nМАГАЗИН — U: улучшения") : "") +
              (progress.wall == 1 ? $"\n{abilityControl}: заряженный удар ({game.ChargeProgress * 100f:0}%)" :
                  progress.wall == 2 ? $"\n{abilityControl}: резонанс ({game.AbilityRemaining:0.0} с)" : "");
        if (damageLabel != null) damageLabel.text = $"Урон +1   •   {game.DamageCost} монет";
        if (speedLabel != null) speedLabel.text = $"Скорость +1   •   {game.SpeedCost} монет";
        if (abilityLabel != null) abilityLabel.text = $"Способность +1   •   {game.AbilityCost} монет";
        if (abilityButton != null) hud.SetLocalElementVisible(abilityButton,
            progress.wall > 0 && !progress.completed);
    }

    public void ShowReward(int coins)
    {
        if (rewardLabel == null) return;
        rewardLabel.text = "+" + coins + " монет";
        rewardLabel.gameObject.SetActive(true);
        rewardUntil = Time.unscaledTime + .85f;
    }

    private void ToggleShop()
    {
        if (game == null || inputCoordinator == null) return;
        shopOpen = !shopOpen;
        shopPanel.gameObject.SetActive(shopOpen);
        if (shopOpen) inputCoordinator.Acquire(ShopInputOwner);
        else inputCoordinator.Release(ShopInputOwner);
        Refresh();
    }

    private void OnDestroy()
    {
        MinecraftButtonFactory.PlatformModeChanged -= Refresh;
        if (shopOpen && inputCoordinator != null) inputCoordinator.Release(ShopInputOwner);
        if (statusPanel != null) Destroy(statusPanel.gameObject);
        if (shopPanel != null) Destroy(shopPanel.gameObject);
        if (rewardLabel != null) Destroy(rewardLabel.gameObject);
        if (shopButton != null) Destroy(shopButton.gameObject);
    }
}
#endif
