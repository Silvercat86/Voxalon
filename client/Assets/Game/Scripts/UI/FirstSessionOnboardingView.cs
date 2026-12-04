#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Renders an online or offline pack while evaluating goals locally.</summary>
public sealed class FirstSessionOnboardingView : MonoBehaviour
{
    private const string CursorOwner = "tutorial";
    private const string OfflinePackResource = "Content/Tutorial/offline";
    private NetworkManager network;
    private Inventory inventory;
    private Player player;
    private UIController ui;
    private UiInputCoordinator input;
    private GameObject panel;
    private IClientGameUiLayer onboardingLayer;
    private TMP_Text progress;
    private TMP_Text message;
    private JsonTutorialStep[] steps;
    private JsonLocalizedText desktopHint;
    private JsonLocalizedText mobileHint;
    private string progressKey;
    private int stepIndex;
    private float movedDistance;
    private Vector3 previousPosition;
    private bool hasPreviousPosition;
    private bool ownsCursor;
    private ClientGameUiBindingScope bindings;

    public void Initialize(NetworkManager source, Inventory playerInventory, Player localPlayer,
        UIController uiController, UiInputCoordinator inputCoordinator)
    {
        BindCommon(playerInventory, localPlayer, inputCoordinator);
        ui = uiController ?? throw new ArgumentNullException(nameof(uiController));
        network = source ?? throw new ArgumentNullException(nameof(source));
        bindings.Bind(() => network.SessionReadyChanged += OnSessionReadyChanged,
            () => network.SessionReadyChanged -= OnSessionReadyChanged);
        bindings.Bind(() => network.TutorialPackReceived += OnTutorialPackReceived,
            () => network.TutorialPackReceived -= OnTutorialPackReceived);
        bindings.Bind(() => network.ShopActionConfirmed += OnShopActionConfirmed,
            () => network.ShopActionConfirmed -= OnShopActionConfirmed);
        bindings.Bind(() => network.RegionCreatedReceived += OnRegionCreated,
            () => network.RegionCreatedReceived -= OnRegionCreated);
        if (network.IsSessionReady) OnSessionReadyChanged(true);
    }

    public void InitializeOffline(Inventory playerInventory, Player localPlayer, UIController uiController,
        UiInputCoordinator inputCoordinator)
    {
        BindCommon(playerInventory, localPlayer, inputCoordinator);
        ui = uiController ?? throw new ArgumentNullException(nameof(uiController));
        TextAsset asset = GameContent.Load<TextAsset>(OfflinePackResource);
        if (asset == null)
        {
            Debug.LogError("Offline tutorial pack is missing: " + OfflinePackResource);
            return;
        }
        try { ApplyPack(JsonUtility.FromJson<JsonWelcomePayload>(asset.text), "offline|local"); }
        catch (Exception exception) { Debug.LogError("Invalid offline tutorial pack: " + exception.Message); }
    }

    private void BindCommon(Inventory playerInventory, Player localPlayer, UiInputCoordinator inputCoordinator)
    {
        if (inventory != null) UnbindRuntime();
        bindings = new ClientGameUiBindingScope();
        inventory = playerInventory ?? throw new ArgumentNullException(nameof(playerInventory));
        player = localPlayer ?? throw new ArgumentNullException(nameof(localPlayer));
        input = inputCoordinator ?? throw new ArgumentNullException(nameof(inputCoordinator));
        bindings.Bind(() => inventory.ContentsChanged += OnInventoryChanged,
            () => inventory.ContentsChanged -= OnInventoryChanged);
        bindings.Bind(() => GameLocalization.Changed += Render,
            () => GameLocalization.Changed -= Render);
        bindings.Bind(() => MinecraftButtonFactory.PlatformModeChanged += Render,
            () => MinecraftButtonFactory.PlatformModeChanged -= Render);
        bindings.Bind(() => ClientCloudPreferences.Loaded += OnCloudPreferencesLoaded,
            () => ClientCloudPreferences.Loaded -= OnCloudPreferencesLoaded);
    }

    public void UnbindRuntime()
    {
        ReleaseCursor();
        if (panel != null) panel.SetActive(false);
        bindings?.Dispose();
        bindings = null;
        network = null;
        inventory = null;
        player = null;
        ui = null;
        input = null;
        steps = null;
        desktopHint = null;
        mobileHint = null;
    }

    private void OnSessionReadyChanged(bool ready)
    {
        ReleaseCursor();
        steps = null;
        if (panel != null) panel.SetActive(false);
        if (ready) network.RequestTutorialPack();
    }

    private void OnTutorialPackReceived(JsonWelcomePayload pack)
    {
        if (network == null || !network.IsSessionReady) return;
        ApplyPack(pack, network.TutorialServerKey + "|" + network.TutorialPlayerKey);
    }

    private void ApplyPack(JsonWelcomePayload pack, string ownerKey)
    {
        if (!ValidPack(pack))
        {
            Debug.LogWarning("Ignoring invalid tutorial pack");
            return;
        }
        steps = pack.steps;
        desktopHint = pack.tutorialHintI18n;
        mobileHint = pack.tutorialHintMobileI18n;
        progressKey = "tutorial_v2_" + Hash128.Compute(ownerKey + "|" + pack.packId + "|" + pack.packVersion);
        bool cloudStarted;
        stepIndex = Mathf.Clamp(ClientCloudPreferences.TutorialStep(progressKey,
            ClientCloudPlayerPrefs.GetInt(progressKey, 0), out cloudStarted), 0, steps.Length);
        ClientCloudPlayerPrefs.SetInt(progressKey, stepIndex);
        if (cloudStarted) ClientCloudPlayerPrefs.SetInt(progressKey + "_started", 1);
        ClientCloudPlayerPrefs.Save();
        if (network != null && ClientCloudPlayerPrefs.GetInt(progressKey + "_started", 0) == 0)
        {
            network.TrackProductEvent("tutorial_started");
            ClientCloudPlayerPrefs.SetInt(progressKey + "_started", 1);
            ClientCloudPlayerPrefs.Save();
        }
        ClientCloudPreferences.TutorialChanged(progressKey, stepIndex, true);
        if (stepIndex >= steps.Length)
        {
            if (panel != null) panel.SetActive(false);
            return;
        }
        if (panel == null) Build();
        panel.SetActive(true);
        BeginStep();
    }

    private static bool ValidPack(JsonWelcomePayload pack)
    {
        if (pack == null || string.IsNullOrWhiteSpace(pack.packId) || pack.packId.Length > 64 ||
            pack.packVersion < 1 || pack.steps == null || pack.steps.Length < 1 || pack.steps.Length > 24 ||
            !ValidHint(pack.tutorialHintI18n) || !ValidHint(pack.tutorialHintMobileI18n))
            return false;
        foreach (JsonTutorialStep step in pack.steps)
        {
            if (step == null || string.IsNullOrWhiteSpace(step.id) || step.id.Length > 64 ||
                step.textI18n == null || string.IsNullOrWhiteSpace(step.textI18n.ru) ||
                string.IsNullOrWhiteSpace(step.textI18n.en) ||
                step.textI18n.ru.Length > 400 || step.textI18n.en.Length > 400)
                return false;
            if (step.mobileTextI18n != null &&
                (string.IsNullOrWhiteSpace(step.mobileTextI18n.ru) ||
                 string.IsNullOrWhiteSpace(step.mobileTextI18n.en) ||
                 step.mobileTextI18n.ru.Length > 400 || step.mobileTextI18n.en.Length > 400))
                return false;
            switch (step.condition)
            {
                case "move_distance":
                    if (step.amount < 1 || step.amount > 100) return false;
                    break;
                case "inventory_item":
                case "inventory_component":
                    if (step.itemIds == null || step.itemIds.Length < 1 || step.itemIds.Length > 32 ||
                        step.amount < 1 || step.amount > 64) return false;
                    foreach (int id in step.itemIds) if (id < 1 || id > ushort.MaxValue) return false;
                    if (step.condition == "inventory_component" &&
                        (string.IsNullOrWhiteSpace(step.componentKey) || step.componentKey.Length > 80 ||
                         step.componentValue == null || step.componentValue.Length > 80)) return false;
                    break;
                case "shop_action":
                    if (step.windowId != "shop.buy" && step.windowId != "shop.sell" &&
                        step.windowId != "spawn.trader") return false;
                    break;
                case "inventory_region_core":
                    if (step.amount != 1) return false;
                    break;
                case "region_created": break;
                case "open_inventory": break;
                default: return false;
            }
        }
        return true;
    }

    private static bool ValidHint(JsonLocalizedText hint) => hint == null ||
        (!string.IsNullOrWhiteSpace(hint.ru) && !string.IsNullOrWhiteSpace(hint.en) &&
         hint.ru.Length <= 120 && hint.en.Length <= 120);

    private void Update()
    {
        if (steps == null || stepIndex >= steps.Length || (network != null && !network.IsSessionReady)) return;
        if (Input.GetKeyDown(KeyCode.H))
        {
            if (ownsCursor) ReleaseCursor();
            else { input.Acquire(CursorOwner); ownsCursor = true; }
            Render();
        }
        if (steps[stepIndex].condition == "open_inventory")
        {
            if (ui != null && ui.IsInventoryOpen) Advance();
            return;
        }
        if (steps[stepIndex].condition != "move_distance" || player == null) return;
        Vector3 position = player.transform.position;
        if (hasPreviousPosition)
        {
            Vector2 delta = new Vector2(position.x - previousPosition.x, position.z - previousPosition.z);
            if (delta.magnitude < 2f) movedDistance += delta.magnitude;
        }
        previousPosition = position;
        hasPreviousPosition = true;
        if (movedDistance >= steps[stepIndex].amount) Advance();
    }

    private void OnInventoryChanged()
    {
        if (steps == null || stepIndex >= steps.Length) return;
        JsonTutorialStep goal = steps[stepIndex];
        if (goal.condition != "inventory_item" && goal.condition != "inventory_component" &&
            goal.condition != "inventory_region_core") return;
        if (HasRequiredItems(goal)) Advance();
    }

    private bool HasRequiredItems(JsonTutorialStep goal)
    {
        int found = 0;
        for (int slot = 0; slot < PlayerInventoryLayout.TotalSlotCount; slot++)
        {
            InventoryItem item = inventory.GetSessionSlot(slot);
            if (item == null || item.Count < 1) continue;
            if (goal.condition == "inventory_region_core")
            {
                string tier = (int)item.Item == 47 ? "gold" : (int)item.Item == 48 ? "diamond" :
                    (int)item.Item == 51 ? "netherite" : null;
                if (tier != null && item.Components?.Values != null &&
                    item.Components.Values.TryGetValue("game:region_core", out ItemTagValue coreTag) &&
                    coreTag != null && coreTag.Type == ItemTagType.String && coreTag.StringValue == tier)
                    return true;
                continue;
            }
            bool matchingId = false;
            foreach (int id in goal.itemIds)
                if ((int)item.Item == id) { matchingId = true; break; }
            if (!matchingId) continue;
            if (goal.condition == "inventory_component")
            {
                if (item.Components?.Values == null ||
                    !item.Components.Values.TryGetValue(goal.componentKey, out ItemTagValue tag) ||
                    tag == null || tag.Type != ItemTagType.String || tag.StringValue != goal.componentValue)
                    continue;
            }
            found += item.Count;
            if (found >= goal.amount) return true;
        }
        return false;
    }

    private void OnShopActionConfirmed(string windowId, string listingId)
    {
        if (steps == null || stepIndex >= steps.Length) return;
        JsonTutorialStep goal = steps[stepIndex];
        if (goal.condition == "shop_action" && goal.windowId == windowId &&
            (string.IsNullOrEmpty(goal.listingId) || goal.listingId == listingId)) Advance();
    }

    private void OnRegionCreated()
    {
        if (steps != null && stepIndex < steps.Length && steps[stepIndex].condition == "region_created")
            Advance();
    }

    private void BeginStep()
    {
        movedDistance = 0f;
        hasPreviousPosition = false;
        if (network != null && steps != null && stepIndex < steps.Length)
            network.TrackProductEvent("tutorial_step_viewed", steps[stepIndex].id);
        Render();
        OnInventoryChanged();
    }

    private void SkipStep() { Advance(true); ReleaseCursor(); }
    private void SkipAll() { network?.TrackProductEvent("tutorial_skipped_all"); Complete(false); }

    private void Advance(bool skipped = false)
    {
        if (steps == null || stepIndex >= steps.Length) return;
        network?.TrackProductEvent(skipped ? "tutorial_step_skipped" : "tutorial_step_completed", steps[stepIndex].id);
        stepIndex++;
        ClientCloudPlayerPrefs.SetInt(progressKey, stepIndex);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.TutorialChanged(progressKey, stepIndex, true);
        if (stepIndex >= steps.Length) Complete(true);
        else BeginStep();
    }

    private void Complete(bool completedBySteps)
    {
        if (completedBySteps) network?.TrackProductEvent("tutorial_completed");
        if (steps == null) return;
        stepIndex = steps.Length;
        ClientCloudPlayerPrefs.SetInt(progressKey, stepIndex);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.TutorialChanged(progressKey, stepIndex, true);
        ReleaseCursor();
        if (panel != null) panel.SetActive(false);
    }

    private void OnCloudPreferencesLoaded()
    {
        if (steps == null || string.IsNullOrEmpty(progressKey)) return;
        bool cloudStarted;
        int restored = Mathf.Clamp(ClientCloudPreferences.TutorialStep(progressKey,
            ClientCloudPlayerPrefs.GetInt(progressKey, 0), out cloudStarted), 0, steps.Length);
        if (cloudStarted) ClientCloudPlayerPrefs.SetInt(progressKey + "_started", 1);
        if (ClientCloudPlayerPrefs.GetInt(progressKey + "_started", 0) != 0)
            ClientCloudPreferences.TutorialChanged(progressKey, restored, true);
        if (restored <= stepIndex) { ClientCloudPlayerPrefs.Save(); return; }
        stepIndex = restored;
        ClientCloudPlayerPrefs.SetInt(progressKey, stepIndex);
        ClientCloudPlayerPrefs.Save();
        ReleaseCursor();
        if (stepIndex >= steps.Length)
        {
            if (panel != null) panel.SetActive(false);
        }
        else BeginStep();
    }

    private void ReleaseCursor()
    {
        if (!ownsCursor) return;
        ownsCursor = false;
        input?.Release(CursorOwner);
    }

    private void Build()
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(transform);
        onboardingLayer = ui.CreateLayerHandle("RuntimeOnboardingUI", 90);
        GameObject canvasObject = ((IUguiClientGameUiContainer)onboardingLayer.Root).RectTransform.gameObject;
        panel = ClientGameUiElementFactory.Create(canvasObject.transform, "OnboardingPanel", typeof(CanvasRenderer), typeof(Image));
        RectTransform root = (RectTransform)panel.transform;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0f, 1f);
        root.anchoredPosition = new Vector2(24f, -220f);
        root.sizeDelta = new Vector2(600f, 300f);
        MinecraftGuiTheme.ApplyWindow(panel.GetComponent<Image>());
        progress = CreateText(root, "Progress", new Vector2(544f, 44f), 28f);
        progress.rectTransform.anchoredPosition = new Vector2(28f, -32f);
        message = CreateText(root, "Message", new Vector2(544f, 140f), 32f);
        message.rectTransform.anchoredPosition = new Vector2(28f, -130f);
        message.enableAutoSizing = true;
        message.fontSizeMin = 18f;
        message.fontSizeMax = 32f;
        Button skipStep = MinecraftButtonFactory.Create(root, "SkipTutorialStep", SkipStep,
            "Пропустить этап", null, new Vector2(230f, 58f));
        RectTransform skipRect = (RectTransform)skipStep.transform;
        skipRect.anchorMin = skipRect.anchorMax = skipRect.pivot = Vector2.zero;
        skipRect.anchoredPosition = new Vector2(28f, 20f);
        Button skipAll = MinecraftButtonFactory.Create(root, "SkipTutorialAll", SkipAll,
            "Пропустить обучение", null, new Vector2(290f, 58f));
        RectTransform allRect = (RectTransform)skipAll.transform;
        allRect.anchorMin = allRect.anchorMax = allRect.pivot = new Vector2(1f, 0f);
        allRect.anchoredPosition = new Vector2(-28f, 20f);
    }

    private void Render()
    {
        if (panel == null || steps == null || stepIndex >= steps.Length) return;
        bool mobile = MinecraftButtonFactory.MatchesPlatform("mobile");
        JsonLocalizedText hint = mobile ? mobileHint : desktopHint;
        string hintText = hint == null
            ? (mobile ? string.Empty : GameLocalization.Select("H — курсор", "H — cursor"))
            : GameLocalization.Select(hint.ru, hint.en);
        string cursorState = !mobile && ownsCursor && !string.IsNullOrWhiteSpace(hintText)
            ? GameLocalization.Select(" (включён)", " (on)") : string.Empty;
        progress.text = GameLocalization.Select($"Цель {stepIndex + 1}/{steps.Length}",
            $"Goal {stepIndex + 1}/{steps.Length}") +
            (string.IsNullOrWhiteSpace(hintText) ? string.Empty : " · " + hintText + cursorState);
        JsonTutorialStep step = steps[stepIndex];
        JsonLocalizedText text = mobile && step.mobileTextI18n != null
            ? step.mobileTextI18n : step.textI18n;
        message.text = GameLocalization.Select(text.ru, text.en);
    }

    private static TMP_Text CreateText(Transform parent, string name, Vector2 size, float fontSize)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0f, 1f);
        text.rectTransform.pivot = new Vector2(0f, .5f);
        text.rectTransform.sizeDelta = size;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.color = Color.white;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private void OnDestroy()
    {
        UnbindRuntime();
        onboardingLayer?.Dispose();
    }
}
#endif
