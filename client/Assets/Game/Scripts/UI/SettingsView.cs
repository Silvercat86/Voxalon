using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Minimal first-release settings and controls help, backed by ProductSettings.</summary>
public sealed class SettingsView : MonoBehaviour
{
    private UiInputCoordinator inputCoordinator;
    private Func<bool> isDead;
    private GameObject panel;
    private IClientGameUiLayer settingsLayer;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private RectTransform settingsPanel;
    private RectTransform controlsBlock;
    private TMP_Text sensitivityValue;
    private TMP_Text volumeValue;
    private TMP_Text viewDistanceValue;
    private TMP_Text mobileModeValue;
    private TMP_Text controlsText;
    private Action menuClose;
    private Action returnToMainMenu;
    private bool inputLockHeld;
    private Button closeButton;
    private Button mainMenuButton;
    private Button settingsButton;
    private IServerUiSession serverUi;
    private GameModeDefinition selectedGame;
    private ClientGameDefinition selectedClientGame;

    public void ConfigureGame(GameModeDefinition definition, ClientGameDefinition clientGame = null)
    {
        selectedGame = definition;
        selectedClientGame = clientGame;
    }

    public void PrepareForMenu()
    {
        if (panel == null) Build();
    }

    public void Initialize(Func<bool> playerDead, HudHost hud, UiInputCoordinator coordinator, Action returnToMenu)
    {
        if (inputCoordinator != null) return;
        inputCoordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        isDead = playerDead ?? throw new ArgumentNullException(nameof(playerDead));
        returnToMainMenu = returnToMenu ?? throw new ArgumentNullException(nameof(returnToMenu));
        if (panel == null) Build();
        settingsButton = (hud ?? throw new ArgumentNullException(nameof(hud))).AddLocalButton(
            "top_right_actions", "OpenSettings", "Настройки", null, Open, 0, 1000);
        serverUi = GameSession.Current as IServerUiSession;
        if (serverUi != null)
        {
            bindings.Bind(() => serverUi.ServerUiChanged += RefreshHotkeyHint,
                () => serverUi.ServerUiChanged -= RefreshHotkeyHint);
            bindings.Bind(() => GameLocalization.Changed += RefreshHotkeyHint,
                () => GameLocalization.Changed -= RefreshHotkeyHint);
            RefreshHotkeyHint();
        }
    }

    public void Open()
    {
        if (isDead == null || isDead()) return;
        menuClose = null;
        SetRuntimeButtons(true);
        inputCoordinator.Acquire("settings");
        inputLockHeld = true;
        UIController.Instance?.CloseUI();
        panel.SetActive(true);
        Render();
    }

    public void OpenFromMenu(Action onClose)
    {
        if (panel == null) Build();
        menuClose = onClose;
        SetRuntimeButtons(false);
        panel.SetActive(true);
        Render();
    }

    private void Close()
    {
        panel.SetActive(false);
        if (inputLockHeld)
        {
            inputCoordinator?.Release("settings");
            inputLockHeld = false;
        }
        Action callback = menuClose;
        menuClose = null;
        callback?.Invoke();
    }

    public void UnbindRuntime()
    {
        if (panel != null) panel.SetActive(false);
        if (inputLockHeld) inputCoordinator?.Release("settings");
        inputLockHeld = false;
        inputCoordinator = null;
        isDead = null;
        returnToMainMenu = null;
        menuClose = null;
    }

    private void ReturnToMainMenu()
    {
        Action callback = returnToMainMenu;
        Close();
        callback?.Invoke();
    }
    private void Update()
    {
        if (panel != null && panel.activeSelf && menuClose != null)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) Close();
            return;
        }
        if (inputCoordinator == null || isDead == null) return;
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            if (panel.activeSelf) Close();
            else Open();
        }
        else if (Input.GetKeyDown(KeyCode.Escape) && panel.activeSelf) Close();
    }
    private void AdjustSensitivity(int delta) { ProductSettings.Sensitivity += delta; Render(); }
    private void AdjustVolume(float delta) { ProductSettings.MasterVolume += delta; Render(); }
    private void AdjustViewDistance(int delta) { ProductSettings.ViewDistance += delta; Render(); }
    private void ToggleMobileMode()
    {
        MobileControlSchemeSettings.Set(MobileControlSchemeSettings.Current == MobileControlScheme.Gestures
            ? MobileControlScheme.Buttons : MobileControlScheme.Gestures);
        Render();
    }
    private void Build()
    {
        bindings.Bind(() => GameLocalization.Changed += Render,
            () => GameLocalization.Changed -= Render);
        bindings.Bind(() => ClientCloudPreferences.Loaded += Render,
            () => ClientCloudPreferences.Loaded -= Render);
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(transform);
        settingsLayer = ui.CreateLayerHandle("RuntimeSettingsUI", 600);
        GameObject canvasObject = ((IUguiClientGameUiContainer)settingsLayer.Root).RectTransform.gameObject;
        panel = ClientGameUiElementFactory.Create(canvasObject.transform, "SettingsBackdrop", typeof(CanvasRenderer), typeof(Image));
        RectTransform backdrop = (RectTransform)panel.transform;
        backdrop.anchorMin = Vector2.zero; backdrop.anchorMax = Vector2.one;
        backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = MinecraftGuiTheme.WindowBackdropColor;
        var window = ClientGameUiElementFactory.Create(panel.transform, "SettingsPanel", typeof(CanvasRenderer), typeof(Image));
        RectTransform root = (RectTransform)window.transform; root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f); root.sizeDelta = new Vector2(1100f, 820f);
        settingsPanel = root;
        MinecraftGuiTheme.ApplyWindow(window.GetComponent<Image>());
        TMP_Text heading = Text(root, "SettingsTitle", 44f);
        LocalizedLabel.Bind(heading, "Настройки");
        MinecraftTypography.ApplyStrong(heading);
        PlaceTopLeft(heading.rectTransform, new Vector2(42f, 27f), new Vector2(650f, 62f));

        sensitivityValue = AddAdjust(root, "Чувствительность", 108f,
            () => AdjustSensitivity(-1), () => AdjustSensitivity(1));
        volumeValue = AddAdjust(root, "Громкость", 188f,
            () => AdjustVolume(-.1f), () => AdjustVolume(.1f));
        viewDistanceValue = AddAdjust(root, "Дальность прорисовки", 268f,
            () => AdjustViewDistance(-1), () => AdjustViewDistance(1));
        GameObject viewDistanceRow = viewDistanceValue.transform.parent.gameObject;
        viewDistanceRow.SetActive(selectedClientGame == null);
        mobileModeValue = AddAdjust(root, "Мобильное управление", 348f,
            ToggleMobileMode, ToggleMobileMode);
        controlsBlock = CreateBlock(root, "ControlsBlock", new Vector2(30f, 444f),
            new Vector2(1040f, 220f), new Color32(22, 25, 31, 235));
        TMP_Text controlsHeading = Text(controlsBlock, "ControlsTitle", 30f);
        LocalizedLabel.Bind(controlsHeading, "Управление");
        MinecraftTypography.ApplyEmphasis(controlsHeading);
        PlaceTopLeft(controlsHeading.rectTransform, new Vector2(24f, 18f), new Vector2(960f, 40f));
        controlsText = Text(controlsBlock, "Controls", 26f);
        PlaceTopLeft(controlsText.rectTransform, new Vector2(24f, 68f), new Vector2(992f, 132f));

        mainMenuButton = MinecraftButtonFactory.Create(root, "ReturnToMainMenu", ReturnToMainMenu,
            "Главное меню", null, new Vector2(300f, 76f));
        closeButton = MinecraftButtonFactory.Create(root, "CloseSettings", Close, "Готово", null, new Vector2(260f, 76f));
        SetRuntimeButtons(false);
        panel.SetActive(false);
    }

    private void SetRuntimeButtons(bool runtime)
    {
        if (closeButton == null || mainMenuButton == null) return;
        RectTransform closeRect = (RectTransform)closeButton.transform;
        closeRect.anchorMin = closeRect.anchorMax = closeRect.pivot = new Vector2(.5f, 0f);
        closeRect.anchoredPosition = new Vector2(runtime ? 172f : 0f, 42f);
        RectTransform menuRect = (RectTransform)mainMenuButton.transform;
        menuRect.anchorMin = menuRect.anchorMax = menuRect.pivot = new Vector2(.5f, 0f);
        menuRect.anchoredPosition = new Vector2(-172f, 42f);
        mainMenuButton.gameObject.SetActive(runtime);
    }

    private TMP_Text AddAdjust(Transform parent, string label, float top,
        UnityEngine.Events.UnityAction decrease, UnityEngine.Events.UnityAction increase)
    {
        RectTransform row = CreateBlock(parent, label + "Row", new Vector2(30f, top),
            new Vector2(1040f, 68f), new Color32(22, 25, 31, 235));
        TMP_Text text = Text(row, label, 30f);
        text.rectTransform.anchoredPosition = new Vector2(24f, 0f);
        text.rectTransform.sizeDelta = new Vector2(550f, 58f);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        LocalizedLabel.Bind(text, label);
        TMP_Text value = Text(row, "Value", 30f);
        RectTransform valueRect = value.rectTransform;
        valueRect.anchorMin = valueRect.anchorMax = valueRect.pivot = new Vector2(1f, .5f);
        valueRect.anchoredPosition = new Vector2(-180f, 0f);
        valueRect.sizeDelta = new Vector2(190f, 58f);
        value.alignment = TextAlignmentOptions.MidlineRight;

        Button minus = MinecraftButtonFactory.Create(row, label + "Minus", decrease, "−", null, new Vector2(64f, 58f));
        RectTransform left = (RectTransform)minus.transform;
        left.anchorMin = left.anchorMax = left.pivot = new Vector2(1f, .5f);
        left.anchoredPosition = new Vector2(-96f, 0f);
        Button plus = MinecraftButtonFactory.Create(row, label + "Plus", increase, "+", null, new Vector2(64f, 58f));
        RectTransform right = (RectTransform)plus.transform;
        right.anchorMin = right.anchorMax = right.pivot = new Vector2(1f, .5f);
        right.anchoredPosition = new Vector2(-22f, 0f);
        return value;
    }

    private void Render()
    {
        if (sensitivityValue == null) return;
        sensitivityValue.text = ProductSettings.Sensitivity.ToString("0");
        volumeValue.text = Mathf.RoundToInt(ProductSettings.MasterVolume * 100f) + "%";
        if (viewDistanceValue != null) viewDistanceValue.text = ProductSettings.ViewDistance.ToString();
        bool touchControls = MobileGameplayControls.UsesTouchControls();
        mobileModeValue.transform.parent.gameObject.SetActive(touchControls);
        settingsPanel.sizeDelta = new Vector2(1100f, touchControls ? 820f : 740f);
        PlaceTopLeft(controlsBlock, new Vector2(30f, touchControls ? 444f : 348f),
            new Vector2(1040f, 220f));
        bool gestures = MobileControlSchemeSettings.Current == MobileControlScheme.Gestures;
        mobileModeValue.text = gestures
            ? GameLocalization.Select("Жесты", "Gestures")
            : GameLocalization.Select("Кнопки", "Buttons");
        string gameControls = selectedClientGame?.ControlsHint(touchControls);
        if (string.IsNullOrWhiteSpace(gameControls))
            gameControls = selectedGame?.ControlsHint(touchControls, gestures);
        if (!string.IsNullOrEmpty(gameControls))
        {
            controlsText.text = gameControls;
            return;
        }
        if (selectedClientGame != null)
        {
            controlsText.text = GameLocalization.Select(
                "Управление настраивается в игре",
                "Controls are configured by the game");
            return;
        }
        if (!touchControls)
        {
            controlsText.text = GameLocalization.Select(
                "WASD — движение · мышь — обзор · пробел — прыжок\nЛКМ — добывать/атаковать · ПКМ — поставить/открыть\nE — инвентарь · Tab — настройки · T — чат · 1–6 — быстрые слоты",
                "WASD — move · mouse — look · Space — jump\nLeft click — mine/attack · right click — place/open\nE — inventory · Tab — settings · T — chat · 1–6 — hotbar slots");
            return;
        }
        controlsText.text = gestures
            ? GameLocalization.Select(
                "Джойстик — движение · свайп справа — обзор · прыжок — кнопка\nТап справа: противник — удар · блок — поставить/открыть\nУдержание — ломать блок · инвентарь/чат — кнопки экрана",
                "Joystick — move · swipe right side — look · jump — button\nTap right side: opponent — attack · block — place/open\nHold — mine blocks · inventory/chat — on-screen buttons")
            : GameLocalization.Select(
                "Джойстик — движение · свайп справа — обзор · прыжок — кнопка\nМеч — ломать/атаковать · рука — поставить/открыть\nИнвентарь, чат и настройки — кнопки на экране",
                "Joystick — move · swipe right side — look · jump — button\nSword — mine/attack · hand — place/open\nInventory, chat and settings — on-screen buttons");
    }

    private void RefreshHotkeyHint()
    {
        if (serverUi == null) return;
        foreach (ServerUiBuiltInButton button in serverUi.ServerUiBuiltInButtons)
            if (button.Id == "settings")
            { MinecraftButtonFactory.SetHotkeyLabel(settingsButton, button.HotkeyHint); return; }
        MinecraftButtonFactory.SetHotkeyLabel(settingsButton, (ServerUiHotkeyHint)null);
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        settingsLayer?.Dispose();
    }

    private static TMP_Text Text(Transform parent, string name, float size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>(); text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0f, .5f); text.fontSize = size; text.alignment = TextAlignmentOptions.TopLeft; text.color = Color.white; text.textWrappingMode = TextWrappingModes.Normal; return text;
    }

    private static RectTransform CreateBlock(Transform parent, string name, Vector2 topLeft, Vector2 size, Color color)
    {
        var block = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)block.transform;
        PlaceTopLeft(rect, topLeft, size);
        Image image = block.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static void PlaceTopLeft(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(position.x, -position.y);
        rect.sizeDelta = size;
    }
}
