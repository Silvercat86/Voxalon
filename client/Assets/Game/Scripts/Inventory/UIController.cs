#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class UIController : MonoBehaviour
{
    private const float CloseWindowButtonSize = 100.8f;
    public static UIController Instance { get; private set; }
    private Player player;
    private Inventory inventory;
    private IGameSession session;
    private GameObject inventoryScreen;
    private IClientGameUiLayer inventoryLayer;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private GameObject toolbeltScreen;
    private RectTransform toolbeltSelection;
    private RectTransform toolbeltBackground;
    private RectTransform[] toolbeltSlots;
    private readonly Vector3[] toolbeltSlotCorners = new Vector3[4];
    private InfoPanel itemInfoPanel;
    private InfoPanel hudInfoPanel;
    private CraftingTradeView craftingTradeView;
    private ServerUiHost serverUiHost;
    private HudHost hudHost;
    private UiInputCoordinator inputCoordinator;
    private RectTransform inventoryWindow;
    private RectTransform inventoryBackdrop;
    private RectTransform windowGroup;
    private RectTransform closeWindowButton;
    private ContainerWindowView activeContainerWindow;
    private ContainerAddress? serverBoundContainer;
    private GameObject screenSwitchButtons;
    private GameObject shopSwitchButtons;
    private Button buyerSwitchButton;
    private Button shopSwitchButton;
    private Button openCraftingButton;
    private UiModeButtonGroup inventoryModes;
    private UiModeButtonGroup shopModes;
    private static Sprite craftingButtonIcon;
    private bool initialized;
    private bool arcadePresentation;
    private string userOpenedWindowId;
    private string userWindowOpenId;
    private float userWindowOpenedAt;

    public event Action<string, string> UserServerWindowOpened;

    public bool IsInventoryOpen => inventoryScreen != null && inventoryScreen.activeSelf;
    public HudHost Hud => hudHost;
    public UiInputCoordinator InputCoordinator => inputCoordinator;
    public void SetArcadePresentation(bool enabled)
    {
        arcadePresentation = enabled;
        if (enabled) CloseUI();
        if (toolbeltScreen != null) toolbeltScreen.SetActive(!enabled);
        if (openCraftingButton != null) openCraftingButton.gameObject.SetActive(!enabled);
    }

    public bool IsCurrentUserOpenedWindow(string windowId, string openId, float maxAgeSeconds) =>
        IsInventoryOpen && serverUiHost != null && serverUiHost.IsOpen &&
        string.Equals(serverUiHost.CurrentWindowId, windowId, StringComparison.Ordinal) &&
        string.Equals(userOpenedWindowId, windowId, StringComparison.Ordinal) &&
        !string.IsNullOrEmpty(openId) &&
        string.Equals(userWindowOpenId, openId, StringComparison.Ordinal) &&
        Time.realtimeSinceStartup - userWindowOpenedAt <= maxAgeSeconds;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    public void Initialize(World world, Player localPlayer, Inventory inventoryAdapter)
    {
        if (initialized) return;
        _ = world ?? throw new ArgumentNullException(nameof(world));
        player = localPlayer ?? throw new ArgumentNullException(nameof(localPlayer));
        inventory = inventoryAdapter ?? throw new ArgumentNullException(nameof(inventoryAdapter));
        session = GameSession.Current ?? throw new InvalidOperationException("UI requires an active game session");
        hudHost = GetComponent<HudHost>();
        if (hudHost == null) hudHost = gameObject.AddComponent<HudHost>();
        hudHost.Initialize(transform);
        hudInfoPanel = hudHost.CanvasRoot.GetComponent<InfoPanel>();
        inputCoordinator = GetComponent<UiInputCoordinator>();
        if (inputCoordinator == null) inputCoordinator = gameObject.AddComponent<UiInputCoordinator>();
        inputCoordinator.Initialize(player.InputReader, () => player.IsDead);
        ClientGameUiService clientUi = GetComponent<ClientGameUiService>();
        clientUi.BindInputGate(inputCoordinator);
        clientUi.BindInputService(inputCoordinator);
        VoxelGameplayOverlayView overlay = GetComponent<VoxelGameplayOverlayView>();
        if (overlay == null) overlay = gameObject.AddComponent<VoxelGameplayOverlayView>();
        overlay.Initialize(transform, player.transform);
        toolbeltScreen = BuildToolbelt(session);
        inventoryScreen = BuildInventoryScreen(session);
        inventoryScreen.SetActive(false);
        Vector2 slotSize = ContainerSlotStyle.MinecraftToolbelt.Size;
        openCraftingButton = hudHost.AddLocalButton("hotbar_right", "OpenCraftingButton",
            string.Empty, GetCraftingButtonIcon(), OpenCrafting, 10, 1000, slotSize);
        RectTransform craftingIcon = openCraftingButton.transform.Find("Icon") as RectTransform;
        if (craftingIcon != null)
        {
            craftingIcon.anchorMin = craftingIcon.anchorMax = craftingIcon.pivot = new Vector2(.5f, .5f);
            craftingIcon.sizeDelta = slotSize * .72f;
            craftingIcon.anchoredPosition = Vector2.zero;
        }
        if (session is IServerUiSession serverUi)
        {
            hudHost.BindServerUi(serverUi, OpenServerWindow);
            bindings.Bind(() => serverUi.ServerUiChanged += RefreshHotkeyHints,
                () => serverUi.ServerUiChanged -= RefreshHotkeyHints);
            bindings.Bind(() => GameLocalization.Changed += RefreshHotkeyHints,
                () => GameLocalization.Changed -= RefreshHotkeyHints);
            bindings.Bind(() => serverUi.ServerUiNavigationRequested += OnServerUiNavigationRequested,
                () => serverUi.ServerUiNavigationRequested -= OnServerUiNavigationRequested);
            RefreshHotkeyHints();
        }
        bindings.Bind(() => session.ContainerOpened += OnContainerOpened,
            () => session.ContainerOpened -= OnContainerOpened);
        bindings.Bind(() => session.ContainerClosed += OnContainerClosed,
            () => session.ContainerClosed -= OnContainerClosed);
        if (session is IFurnaceStateSource furnaceSource)
            bindings.Bind(() => furnaceSource.FurnaceStateChanged += OnFurnaceStateChanged,
                () => furnaceSource.FurnaceStateChanged -= OnFurnaceStateChanged);
        UpdateToolbeltSelection();
        initialized = true;
    }

    private void Start()
    {
        if (!initialized) throw new InvalidOperationException("UIController requires GameBootstrap initialization before Start");
    }

    private void Update()
    {
        if (!initialized || IsInputFieldFocused() || arcadePresentation) return;
        UpdateToolbeltSelection();
        if (inputCoordinator.IsHeld("settings")) return;
        if (Input.GetKeyDown(KeyCode.E)) ToggleInventory();
        else if (Input.GetKeyDown(KeyCode.Escape) && IsInventoryOpen) CloseUI();
        else TryOpenRecommendedServerHotkey();
    }

    private void LateUpdate()
    {
        if (!IsInventoryOpen || closeWindowButton == null || windowGroup == null) return;
        RectTransform currentWindow = activeContainerWindow != null
            ? (RectTransform)activeContainerWindow.transform
            : craftingTradeView != null && craftingTradeView.IsOpen
                ? craftingTradeView.WindowRect
                : serverUiHost != null && serverUiHost.IsOpen
                    ? serverUiHost.CurrentWindowRect
                    : inventoryWindow;
        if (currentWindow == null) return;
        Vector2 windowSize = currentWindow.rect.size;
        if (windowSize.x <= 0f || windowSize.y <= 0f ||
            inventoryBackdrop.rect.width <= 0f || inventoryBackdrop.rect.height <= 0f) return;
        ServerUiChromeStyle closeStyle = serverUiHost != null && serverUiHost.IsOpen
            ? serverUiHost.CurrentWindow?.CloseStyle : null;
        float closeSize = closeStyle?.Width ?? CloseWindowButtonSize;
        const float gap = 20f;
        const float margin = 24f;
        bool hasModeButtons = (screenSwitchButtons != null && screenSwitchButtons.activeSelf) ||
            (shopSwitchButtons != null && shopSwitchButtons.activeSelf);
        float sidebarWidth = hasModeButtons
            ? Mathf.Max(closeSize, HudHost.StandardActionButtonSize.x)
            : closeSize;
        float fullWidth = windowSize.x + gap + sidebarWidth;
        float availableWidth = Mathf.Max(1f, inventoryBackdrop.rect.width - margin * 2f);
        float availableHeight = Mathf.Max(1f, inventoryBackdrop.rect.height - margin * 2f);
        float scale = Mathf.Min(1f, availableWidth / fullWidth, availableHeight / windowSize.y);
        windowGroup.sizeDelta = windowSize;
        windowGroup.localScale = Vector3.one * scale;
        ServerUiWindow serverWindow = serverUiHost != null && serverUiHost.IsOpen
            ? serverUiHost.CurrentWindow : null;
        if (serverWindow?.WindowAnchor != null)
        {
            windowGroup.anchorMin = windowGroup.anchorMax =
                ServerPrimitiveView.AnchorPoint(serverWindow.WindowAnchor);
            windowGroup.anchoredPosition = new Vector2(serverWindow.WindowX, -serverWindow.WindowY);
        }
        else
        {
            windowGroup.anchorMin = windowGroup.anchorMax = new Vector2(.5f, .5f);
            windowGroup.anchoredPosition = new Vector2(-(gap + sidebarWidth) * .5f * scale, 0f);
        }
        ApplyCloseStyle(closeStyle, windowSize, gap);
        float modeButtonX = windowSize.x * .5f + gap + HudHost.StandardActionButtonSize.x * .5f;
        AlignModeButtons(screenSwitchButtons, modeButtonX);
        AlignModeButtons(shopSwitchButtons, modeButtonX);
    }

    private void ApplyCloseStyle(ServerUiChromeStyle style, Vector2 windowSize, float gap)
    {
        Button button = closeWindowButton.GetComponent<Button>();
        Image image = closeWindowButton.GetComponent<Image>();
        TMP_Text glyph = closeWindowButton.Find("Text")?.GetComponent<TMP_Text>();
        if (style == null)
        {
            closeWindowButton.gameObject.SetActive(true);
            closeWindowButton.anchorMin = closeWindowButton.anchorMax = closeWindowButton.pivot =
                new Vector2(.5f, .5f);
            closeWindowButton.sizeDelta = new Vector2(CloseWindowButtonSize, CloseWindowButtonSize);
            closeWindowButton.anchoredPosition = new Vector2(
                windowSize.x * .5f + gap + CloseWindowButtonSize * .5f,
                windowSize.y * .5f - CloseWindowButtonSize * .5f);
            if (button != null) MinecraftGuiTheme.ApplyButton(button);
            if (glyph != null) { glyph.text = "×"; glyph.fontSize = 56f; glyph.color = Color.white;
                glyph.margin = Vector4.zero; glyph.fontStyle = FontStyles.Normal;
                glyph.verticalAlignment = VerticalAlignmentOptions.Middle;
                glyph.alignment = TextAlignmentOptions.Center; glyph.enableAutoSizing = true;
                MinecraftTypography.ApplyEmphasis(glyph); }
            return;
        }
        closeWindowButton.gameObject.SetActive(!style.Hidden);
        ServerPrimitiveView.Place(closeWindowButton, style.X, style.Y,
            style.Width, style.Height, style.Anchor ?? "top_right", style.Pivot);
        if (button != null) MinecraftGuiTheme.ApplyButton(button);
        if (image != null)
        {
            if (!string.IsNullOrEmpty(style.Asset)) MinecraftGuiTheme.ApplyServerUiImage(image, style.Asset);
            if (!string.IsNullOrEmpty(style.BackgroundColor) &&
                ColorUtility.TryParseHtmlString(style.BackgroundColor, out Color background))
                image.color = background;
        }
        if (glyph != null)
        {
            glyph.text = style.Text ?? "×";
            glyph.fontSize = style.FontSize;
            glyph.enableAutoSizing = style.AutoSize;
            if (glyph.enableAutoSizing)
            {
                glyph.fontSizeMin = style.MinFontSize >= 12f ? style.MinFontSize : 12f;
                glyph.fontSizeMax = style.FontSize;
            }
            if (style.FontStyle == "bold") MinecraftTypography.ApplyStrong(glyph);
            else MinecraftTypography.ApplyBody(glyph);
            glyph.alignment = style.Align == "left" ? TextAlignmentOptions.MidlineLeft :
                style.Align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center;
            glyph.margin = Vector4.one * style.Padding;
            glyph.fontStyle = style.FontStyle == "bold" ? FontStyles.Bold :
                style.FontStyle == "italic" ? FontStyles.Italic : FontStyles.Normal;
            if (style.VerticalAlign == "top") glyph.verticalAlignment = VerticalAlignmentOptions.Top;
            else if (style.VerticalAlign == "bottom") glyph.verticalAlignment = VerticalAlignmentOptions.Bottom;
            else glyph.verticalAlignment = VerticalAlignmentOptions.Middle;
            glyph.color = !string.IsNullOrEmpty(style.Color) &&
                ColorUtility.TryParseHtmlString(style.Color, out Color foreground)
                    ? foreground : Color.white;
        }
    }

    private static void AlignModeButtons(GameObject group, float x)
    {
        if (group == null) return;
        foreach (RectTransform button in group.transform)
            button.anchoredPosition = new Vector2(x, button.anchoredPosition.y);
    }

    private void TryOpenRecommendedServerHotkey()
    {
        if (!(session is IServerUiSession serverUi) || player.IsDead) return;
        foreach (ServerUiEntryPoint entryPoint in serverUi.ServerUiEntryPoints)
        {
            if (!MinecraftButtonFactory.MatchesPlatform(entryPoint.PlatformOnly) ||
                !TryParseRecommendedHotkey(entryPoint.RecommendedHotkey, out KeyCode key) ||
                !Input.GetKeyDown(key)) continue;
            if (IsInventoryOpen && serverUiHost != null &&
                serverUiHost.CurrentWindowId == entryPoint.TargetWindowId)
                CloseUI();
            else
                OpenServerWindow(entryPoint.TargetWindowId);
            return;
        }
    }

    public static bool TryParseRecommendedHotkey(string value, out KeyCode key)
    {
        key = KeyCode.None;
        if (string.IsNullOrWhiteSpace(value) || value.Length != 1) return false;
        char letter = char.ToUpperInvariant(value[0]);
        return letter >= 'A' && letter <= 'Z' && Enum.TryParse(letter.ToString(), out key);
    }

    public void ToggleInventory()
    {
        if (!initialized || arcadePresentation) return;
        if (IsInventoryOpen) CloseUI(); else OpenInventory();
    }

    public void OpenInventory()
    {
        OpenInventory(false);
    }

    private void OpenInventory(bool preserveContainer)
    {
        if (!initialized || player.IsDead || arcadePresentation) return;
        userOpenedWindowId = null;
        userWindowOpenId = null;
        itemInfoPanel?.HideDescription();
        hudInfoPanel?.HideDescription();
        if (!IsInventoryOpen)
        {
            inventoryScreen.SetActive(true);
            toolbeltScreen.SetActive(false);
            inventory.OnInventoryOpen();
            inputCoordinator.Acquire("inventory");
        }
        if (craftingTradeView != null) craftingTradeView.Close();
        serverUiHost?.Close();
        if (activeContainerWindow != null)
        {
            ContainerWindowView opened = activeContainerWindow;
            activeContainerWindow = null;
            if (preserveContainer) serverBoundContainer = opened.Primary;
            else session.CloseContainer(opened.Primary);
            opened.gameObject.SetActive(false);
            opened.Close();
        }
        if (!preserveContainer) CloseServerBoundContainer();
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(true);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(true);
        if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
        inventoryModes?.Select("inventory");
    }

    public void OpenCrafting()
    {
        if (!initialized || player.IsDead || arcadePresentation || craftingTradeView == null) return;
        OpenInventory();
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(false);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(true);
        if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
        craftingTradeView.Open();
        inventoryModes?.Select("crafting");
    }

    public bool OpenServerWindow(string windowId) => OpenServerWindowInternal(windowId, true);

    private bool OpenServerWindowInternal(string windowId, bool userInitiated)
    {
        if (!initialized || player.IsDead || serverUiHost == null) return false;
        bool preserveContainer = CanBindServerWindow(windowId);
        OpenInventory(preserveContainer);
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(false);
        bool opened = serverUiHost.Open(windowId);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(!opened);
        if (shopSwitchButtons != null)
        {
            bool showModes = opened && shopModes != null && shopModes.Contains(windowId) &&
                shopModes.AllModesAvailable(serverUiHost.HasWindow);
            if (showModes) shopModes.Select(windowId);
            shopSwitchButtons.SetActive(showModes);
        }
        if (!opened)
        {
            CloseServerBoundContainer();
            if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(true);
        }
        else if (userInitiated)
        {
            userOpenedWindowId = windowId;
            userWindowOpenId = Guid.NewGuid().ToString("N");
            userWindowOpenedAt = Time.realtimeSinceStartup;
            UserServerWindowOpened?.Invoke(windowId, userWindowOpenId);
        }
        return opened;
    }

    private bool CanBindServerWindow(string windowId)
    {
        ContainerAddress? address = activeContainerWindow != null
            ? activeContainerWindow.Primary : serverBoundContainer;
        if (!address.HasValue || !(session is IServerUiSession serverUi) ||
            !serverUi.TryGetServerUiWindow(windowId, out ServerUiWindow window)) return false;
        string kind = address.Value.Kind == ContainerKind.Chest ? "chest" :
            address.Value.Kind == ContainerKind.Furnace ? "furnace" : null;
        if (kind == null) return false;
        foreach (ServerUiPrimitive primitive in window.Primitives)
            if (primitive.Kind == "item_slot" && primitive.ContainerKind == kind &&
                primitive.ContainerId == address.Value.Id) return true;
        return false;
    }

    private void CloseServerBoundContainer()
    {
        if (!serverBoundContainer.HasValue) return;
        ContainerAddress address = serverBoundContainer.Value;
        serverBoundContainer = null;
        session.CloseContainer(address);
    }

    private void OnServerUiNavigationRequested(string windowId) => OpenServerWindowInternal(windowId, false);

    public void CloseUI()
    {
        if (!initialized || !IsInventoryOpen) return;
        userOpenedWindowId = null;
        userWindowOpenId = null;
        itemInfoPanel?.HideDescription();
        if (craftingTradeView != null) craftingTradeView.Close();
        serverUiHost?.Close();
        if (activeContainerWindow != null)
        {
            session.CloseContainer(activeContainerWindow.Primary);
            activeContainerWindow = null;
        }
        CloseServerBoundContainer();
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(true);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(true);
        if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
        inventoryScreen.SetActive(false);
        toolbeltScreen.SetActive(!arcadePresentation);
        inventory.OnInventoryClose();
        inputCoordinator.Release("inventory");
    }

    private void OnContainerOpened(ContainerAddress address)
    {
        if (address.Equals(ContainerAddress.PlayerInventory) || !initialized) return;
        if (activeContainerWindow != null && activeContainerWindow.Primary.Equals(address)) return;
        if (serverBoundContainer.HasValue && serverBoundContainer.Value.Equals(address)) return;
        OpenInventory();
        craftingTradeView?.Close();
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(false);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(false);
        if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
        activeContainerWindow?.Close();
        string key = address.Kind == ContainerKind.Chest ? "chest" :
            address.Kind == ContainerKind.Furnace ? "furnace" : "trader";
        activeContainerWindow = ContainerWindowView.Create(windowGroup, key, address,
            session.Containers, session);
        BindItemInfo(activeContainerWindow.transform);
    }

    private void OnContainerClosed(ContainerAddress address)
    {
        if (serverBoundContainer.HasValue && serverBoundContainer.Value.Equals(address))
        {
            serverBoundContainer = null;
            serverUiHost?.Close();
            itemInfoPanel?.HideDescription();
            if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(true);
            if (screenSwitchButtons != null) screenSwitchButtons.SetActive(true);
            if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
            return;
        }
        if (activeContainerWindow == null || !activeContainerWindow.Primary.Equals(address)) return;
        itemInfoPanel?.HideDescription();
        activeContainerWindow.Close();
        activeContainerWindow = null;
        if (inventoryWindow != null) inventoryWindow.gameObject.SetActive(true);
        if (screenSwitchButtons != null) screenSwitchButtons.SetActive(true);
        if (shopSwitchButtons != null) shopSwitchButtons.SetActive(false);
    }

    private void OnFurnaceStateChanged(FurnaceStateEvent state) => activeContainerWindow?.SetFurnaceState(state);

    private void OnDestroy()
    {
        bindings.Dispose();
        inventoryLayer?.Dispose();
        inventoryLayer = null;
        if (Instance == this) Instance = null;
    }

    private GameObject BuildInventoryScreen(IGameSession session)
    {
        EnsureEventSystem();
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) throw new InvalidOperationException("UI service was not initialized by HudHost");
        inventoryLayer = ui.CreateLayerHandle("RuntimeInventoryUI", 200);
        GameObject canvasObject = ((IUguiClientGameUiContainer)inventoryLayer.Root).RectTransform.gameObject;

        RectTransform blocker = CreatePanel(canvasObject.transform, "InputBlocker", MinecraftGuiTheme.WindowBackdropColor);
        Stretch(blocker);
        inventoryBackdrop = blocker;
        var groupObject = ClientGameUiElementFactory.Create(blocker.transform, "WindowGroup");
        windowGroup = (RectTransform)groupObject.transform;
        windowGroup.anchorMin = windowGroup.anchorMax = windowGroup.pivot = new Vector2(.5f, .5f);
        windowGroup.sizeDelta = UiWindowCatalog.Get("inventory").Size;
        RectTransform window = CreatePanel(windowGroup, "InventoryWindow", Color.white);
        inventoryWindow = window;
        MinecraftGuiTheme.ApplyWindow(window.GetComponent<Image>());
        window.anchorMin = window.anchorMax = window.pivot = new Vector2(0.5f, 0.5f);
        window.sizeDelta = UiWindowCatalog.Get("inventory").Size;

        RectTransform armor = CreateGridRoot(window, "Equipment", new Vector2(32f, -40f), new Vector2(150f, 612f));
        ContainerGridBuilder.CreateGrid(armor, new ContainerAddress(ContainerKind.PlayerEquipment, 0), 0, 4, 1,
            session.Containers, session);

        ContainerScrollGridView storage = ContainerScrollGridView.Create(window, ContainerAddress.PlayerInventory,
            PlayerInventoryLayout.HotbarSlotCount, PlayerInventoryLayout.MainSlotCount, 6, 3,
            session.Containers, session);
        RectTransform storageRect = (RectTransform)storage.transform;
        storageRect.anchorMin = storageRect.anchorMax = storageRect.pivot = new Vector2(0f, 1f);
        storageRect.anchoredPosition = new Vector2(206f, -40f);

        RectTransform hotbar = CreateGridRoot(window, "Hotbar", new Vector2(206f, -522f), new Vector2(920f, 150f));
        ContainerGridBuilder.CreateGrid(hotbar, ContainerAddress.PlayerInventory, 0, 6, 6,
            session.Containers, session);
        Crafting crafting = UnityEngine.Object.FindAnyObjectByType<Crafting>();
        if (crafting != null)
        {
            craftingTradeView = blocker.gameObject.AddComponent<CraftingTradeView>();
            craftingTradeView.Initialize(windowGroup, crafting);
        }
        if (session is IServerUiSession serverUi)
        {
            serverUiHost = blocker.gameObject.AddComponent<ServerUiHost>();
            serverUiHost.Initialize(windowGroup, serverUi, session.Inventory, OpenServerWindow);
            bindings.Bind(() => serverUiHost.ActiveWindowRemoved += OpenInventory,
                () => serverUiHost.ActiveWindowRemoved -= OpenInventory);
        }
        BuildScreenSwitchButtons(windowGroup);
        if (serverUiHost != null) BuildShopSwitchButtons(windowGroup);
        Button close = MinecraftButtonFactory.Create(windowGroup, "CloseWindow", CloseUI,
            "×", null, new Vector2(CloseWindowButtonSize, CloseWindowButtonSize));
        closeWindowButton = (RectTransform)close.transform;
        closeWindowButton.anchorMin = closeWindowButton.anchorMax = closeWindowButton.pivot =
            new Vector2(.5f, .5f);
        closeWindowButton.anchoredPosition = new Vector2(
            window.sizeDelta.x * .5f + 20f + CloseWindowButtonSize * .5f,
            window.sizeDelta.y * .5f - CloseWindowButtonSize * .5f);
        TMP_Text closeGlyph = closeWindowButton.Find("Text")?.GetComponent<TMP_Text>();
        if (closeGlyph != null)
        {
            closeGlyph.fontSize = 56f;
            closeGlyph.fontSizeMin = 33.6f;
            closeGlyph.fontSizeMax = 56f;
        }
        itemInfoPanel = canvasObject.AddComponent<InfoPanel>();
        itemInfoPanel.Initialize(canvasObject.transform);
        BindItemInfo(canvasObject.transform);
        return canvasObject;
    }

    private GameObject BuildToolbelt(IGameSession activeSession)
    {
        var frameObject = ClientGameUiElementFactory.Create(hudHost.CanvasRoot, "ToolbeltFrame");
        RectTransform frame = (RectTransform)frameObject.transform;
        frame.anchorMin = frame.anchorMax = new Vector2(0.5f, 0f);
        frame.pivot = new Vector2(0.5f, 0f);
        frame.anchoredPosition = new Vector2(0f, 24f);
        frame.sizeDelta = new Vector2(915f, 180f);

        RectTransform background = CreatePanel(frame, "Background", Color.white);
        toolbeltBackground = background;
        background.anchorMin = background.anchorMax = background.pivot = new Vector2(0.5f, 0f);
        background.anchoredPosition = Vector2.zero;
        background.sizeDelta = new Vector2(915f, 165f);
        MinecraftGuiTheme.ApplyToolbelt(background.GetComponent<Image>());

        RectTransform grid = CreateGridRoot(frame, "Slots", Vector2.zero, new Vector2(900f, 150f));
        grid.anchorMin = grid.anchorMax = grid.pivot = new Vector2(0.5f, 0f);
        var slots = ContainerGridBuilder.CreateGrid(grid, ContainerAddress.PlayerInventory, 0, 6, 6,
            activeSession.Containers, activeSession, ContainerSlotStyle.MinecraftToolbelt, Vector2.zero);
        toolbeltSlots = new RectTransform[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            toolbeltSlots[i] = (RectTransform)slots[i].transform;
            InventorySlot slot = slots[i].GetComponent<InventorySlot>();
            InventorySlot boundSlot = slot;
            bindings.Bind(() => boundSlot.Clicked += OnToolbeltSlotClicked,
                () => boundSlot.Clicked -= OnToolbeltSlotClicked);
            hudInfoPanel?.BindSlot(slot, slots[i], false);
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(grid);

        var selectionObject = ClientGameUiElementFactory.Create(frame, "SelectedSlot", typeof(CanvasRenderer), typeof(Image));
        toolbeltSelection = (RectTransform)selectionObject.transform;
        toolbeltSelection.anchorMin = toolbeltSelection.anchorMax = toolbeltSelection.pivot = new Vector2(0.5f, 0.5f);
        Image selectionImage = selectionObject.GetComponent<Image>();
        MinecraftGuiTheme.ApplySelection(selectionImage);
        selectionImage.raycastTarget = false;
        Image toolbeltImage = background.GetComponent<Image>();
        if (selectionImage.sprite != null && toolbeltImage.sprite != null)
        {
            Vector2 selectionSourceSize = selectionImage.sprite.rect.size;
            Vector2 toolbeltSourceSize = toolbeltImage.sprite.rect.size;
            Vector2 toolbeltDisplaySize = background.rect.size;
            toolbeltSelection.sizeDelta = new Vector2(
                selectionSourceSize.x * toolbeltDisplaySize.x / toolbeltSourceSize.x,
                selectionSourceSize.y * toolbeltDisplaySize.y / toolbeltSourceSize.y);
        }
        hudHost.RegisterHotbarAnchor(frame);
        return frameObject;
    }

    private void OnToolbeltSlotClicked(InventorySlot slot, PointerEventData.InputButton button)
    {
        if (button != PointerEventData.InputButton.Left || player.IsDead || IsInventoryOpen ||
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return;
        inventory.SelectSlot(slot.Address.Slot);
    }

    private void BuildScreenSwitchButtons(RectTransform blocker)
    {
        var group = ClientGameUiElementFactory.Create(blocker, "ScreenSwitchButtons");
        RectTransform groupRect = (RectTransform)group.transform;
        Stretch(groupRect);
        screenSwitchButtons = group;
        Button inventoryButton = MinecraftButtonFactory.Create(groupRect, "SwitchToInventory", OpenInventory,
            "Инвентарь", null, HudHost.StandardActionButtonSize);
        PlaceModeButton(inventoryButton, 0);
        Button craftingButton = MinecraftButtonFactory.Create(groupRect, "SwitchToCrafting", OpenCrafting,
            "Крафт", null, HudHost.StandardActionButtonSize);
        PlaceModeButton(craftingButton, 1);
        inventoryModes = new UiModeButtonGroup();
        inventoryModes.Register("inventory", inventoryButton);
        inventoryModes.Register("crafting", craftingButton);
        inventoryModes.Select("inventory");
    }

    private void BuildShopSwitchButtons(RectTransform blocker)
    {
        var group = ClientGameUiElementFactory.Create(blocker, "ShopSwitchButtons");
        RectTransform groupRect = (RectTransform)group.transform;
        Stretch(groupRect);
        shopSwitchButtons = group;
        buyerSwitchButton = MinecraftButtonFactory.Create(groupRect, "SwitchToBuyer",
            () => OpenServerWindow("shop.sell"), "Скупщик", null, HudHost.StandardActionButtonSize);
        PlaceModeButton(buyerSwitchButton, 0);
        shopSwitchButton = MinecraftButtonFactory.Create(groupRect, "SwitchToShop",
            () => OpenServerWindow("shop.buy"), "Магазин", null, HudHost.StandardActionButtonSize);
        PlaceModeButton(shopSwitchButton, 1);
        shopModes = new UiModeButtonGroup();
        shopModes.Register("shop.sell", buyerSwitchButton);
        shopModes.Register("shop.buy", shopSwitchButton);
        shopSwitchButtons.SetActive(false);
    }

    private static void PlaceModeButton(Button button, int index)
    {
        RectTransform rect = (RectTransform)button.transform;
        Vector2 size = HudHost.StandardActionButtonSize;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(
            UiWindowCatalog.Get("inventory").Size.x * .5f + 20f + size.x * .5f,
            135f - index * (size.y + 12f));
    }

    private void RefreshHotkeyHints()
    {
        if (!(session is IServerUiSession serverUi)) return;
        foreach (ServerUiBuiltInButton builtIn in serverUi.ServerUiBuiltInButtons)
            if (builtIn.Id == "crafting") MinecraftButtonFactory.SetHotkeyLabel(openCraftingButton, builtIn.HotkeyHint);
        if (buyerSwitchButton != null)
            MinecraftButtonFactory.SetHotkeyLabel(buyerSwitchButton,
                HotkeyHintFor(serverUi, "shop.sell"));
        if (shopSwitchButton != null)
            MinecraftButtonFactory.SetHotkeyLabel(shopSwitchButton,
                HotkeyHintFor(serverUi, "shop.buy"));
    }

    private static ServerUiHotkeyHint HotkeyHintFor(IServerUiSession serverUi, string windowId)
    {
        foreach (ServerUiEntryPoint entryPoint in serverUi.ServerUiEntryPoints)
            if (entryPoint.TargetWindowId == windowId) return entryPoint.HotkeyHint;
        return null;
    }

    private static Sprite GetCraftingButtonIcon()
    {
        if (craftingButtonIcon != null) return craftingButtonIcon;
        Texture2D texture = ItemIconResolver.Resolve(Items.CraftingTable) as Texture2D;
        if (texture == null) return null;
        craftingButtonIcon = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(.5f, .5f), texture.width, 0, SpriteMeshType.FullRect);
        return craftingButtonIcon;
    }

    private void UpdateToolbeltSelection()
    {
        if (session == null || toolbeltSelection == null || toolbeltSlots == null || toolbeltSlots.Length == 0) return;

        int selectedSlot = Mathf.Clamp(session.Inventory.SelectedSlot, 0, toolbeltSlots.Length - 1);
        RectTransform slot = toolbeltSlots[selectedSlot];
        RectTransform frame = (RectTransform)toolbeltSelection.parent;
        slot.GetWorldCorners(toolbeltSlotCorners);

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        for (int i = 0; i < toolbeltSlotCorners.Length; i++)
        {
            Vector3 localCorner = frame.InverseTransformPoint(toolbeltSlotCorners[i]);
            minX = Mathf.Min(minX, localCorner.x);
            maxX = Mathf.Max(maxX, localCorner.x);
        }

        Vector3 hotbarCenterWorld = toolbeltBackground.TransformPoint(toolbeltBackground.rect.center);
        float hotbarCenterY = frame.InverseTransformPoint(hotbarCenterWorld).y;
        // Convert frame-local coordinates to the centered anchors used by the selector.
        toolbeltSelection.anchoredPosition = new Vector2(
            (minX + maxX) * 0.5f - frame.rect.center.x,
            hotbarCenterY - frame.rect.center.y);
    }

    private void BindItemInfo(Transform root)
    {
        foreach (ContainerSlotView view in root.GetComponentsInChildren<ContainerSlotView>(true))
        {
            InventorySlot slot = view.GetComponent<InventorySlot>();
            if (slot == null) continue;
            itemInfoPanel.BindSlot(slot, view);
        }
    }

    private static RectTransform CreatePanel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        value.GetComponent<Image>().color = color;
        return rect;
    }

    private static RectTransform CreateGridRoot(Transform parent, string name, Vector2 position, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name);
        RectTransform rect = (RectTransform)value.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void EnsureEventSystem()
    {
        EventSystem existing = EventSystem.current;
        EventSystem eventSystem = ClientGameUiEventSystem.Ensure(value =>
        {
            if (value.GetComponent<BaseInputModule>() == null)
                value.gameObject.AddComponent<StandaloneInputModule>();
        });
        if (existing == null) DontDestroyOnLoad(eventSystem.gameObject);
    }

    private static bool IsInputFieldFocused()
    {
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return selected != null && (selected.GetComponent<TMP_InputField>() != null || selected.GetComponent<InputField>() != null);
    }

}
#else
using UnityEngine;

/// <summary>Shared HUD/input bridge for products that do not ship Voxalon's inventory UI.</summary>
public sealed class UIController : MonoBehaviour
{
    public static UIController Instance { get; private set; }
    private HudHost hudHost;
    private UiInputCoordinator inputCoordinator;

    public HudHost Hud => hudHost;
    public UiInputCoordinator InputCoordinator => inputCoordinator;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    public void Initialize(World world, Player localPlayer, Inventory inventoryAdapter)
    {
        if (localPlayer == null) throw new System.ArgumentNullException(nameof(localPlayer));
        hudHost = GetComponent<HudHost>();
        if (hudHost == null) hudHost = gameObject.AddComponent<HudHost>();
        hudHost.Initialize(transform);
        inputCoordinator = GetComponent<UiInputCoordinator>();
        if (inputCoordinator == null) inputCoordinator = gameObject.AddComponent<UiInputCoordinator>();
        inputCoordinator.Initialize(localPlayer.InputReader, () => localPlayer.IsDead);
        ClientGameUiService clientUi = GetComponent<ClientGameUiService>();
        clientUi.BindInputGate(inputCoordinator);
        clientUi.BindInputService(inputCoordinator);
        VoxelGameplayOverlayView overlay = GetComponent<VoxelGameplayOverlayView>();
        if (overlay == null) overlay = gameObject.AddComponent<VoxelGameplayOverlayView>();
        overlay.Initialize(transform, localPlayer.transform);
    }

    public void SetArcadePresentation(bool enabled) { }
    public void CloseUI() { }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
#endif
