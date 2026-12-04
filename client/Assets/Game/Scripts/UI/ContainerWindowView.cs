#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Named runtime window for any pair of containers.</summary>
public sealed class ContainerWindowView : MonoBehaviour
{
    public string WindowKey { get; private set; }
    public ContainerAddress Primary { get; private set; }
    private Image burnProgress;
    private Image cookProgress;
    private double burnRemainingMs, burnTotalMs, cookProgressMs, cookTotalMs, furnaceStateReceivedAt;
    private bool furnaceBurning, furnaceCooking;

    public void Close() => Destroy(gameObject);

    public static ContainerWindowView Create(Transform parent, string windowKey, ContainerAddress primary,
        ContainerCollection containers, IInventoryActions actions)
    {
        UiWindowDefinition definition = UiWindowCatalog.Get(windowKey);
        var value = ClientGameUiElementFactory.Create(parent, "Window_" + windowKey, typeof(CanvasRenderer), typeof(Image),
            typeof(ContainerWindowView));
        RectTransform root = (RectTransform)value.transform;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
        root.sizeDelta = definition.Size;
        MinecraftGuiTheme.ApplyWindow(value.GetComponent<Image>());
        var view = value.GetComponent<ContainerWindowView>();
        view.WindowKey = windowKey;
        view.Primary = primary;
        if (!containers.TryGet(primary, out ItemContainerModel model)) return view;
        var compactSlots = new ContainerSlotStyle(new Vector2(82f, 82f),
            new Color32(139, 139, 139, 255), Color.white, 18f);

        if (primary.Kind == ContainerKind.Chest)
        {
            BuildChestLayout(root, root.sizeDelta, model, containers, actions);
        }
        else if (primary.Kind == ContainerKind.Furnace)
        {
            view.BuildFurnaceLayout(root, definition.Size, containers, actions);
        }
        else
        {
            TMP_Text inventoryTitle = CreateText(root, "Инвентарь", "Inventory");
            inventoryTitle.rectTransform.anchoredPosition = new Vector2(54f, -34f);
            TMP_Text containerTitle = CreateText(root, definition.title, definition.titleEn);
            containerTitle.rectTransform.anchoredPosition = new Vector2(654f, -34f);

            ContainerScrollGridView inventoryScroll = ContainerScrollGridView.Create(root,
                ContainerAddress.PlayerInventory, PlayerInventoryLayout.HotbarSlotCount,
                PlayerInventoryLayout.MainSlotCount, 6, 3, containers, actions, compactSlots);
            PlaceScroll(inventoryScroll, new Vector2(54f, -100f));

            ContainerScrollGridView containerScroll = ContainerScrollGridView.Create(root, primary,
                0, model.SlotCount, 6, 3, containers, actions, compactSlots);
            PlaceScroll(containerScroll, new Vector2(654f, -100f));
        }
        return view;
    }

    private static void BuildChestLayout(RectTransform root, Vector2 windowSize, ItemContainerModel chest,
        ContainerCollection containers, IInventoryActions actions)
    {
        const float columnGap = 28f;
        const int columns = PlayerInventoryLayout.HotbarSlotCount;
        const float slotGap = 4f;
        const float hotbarGap = 12f;
        const float slotSize = 140f;
        const float topContentOffset = 100f;

        float panelWidth = CalculateWideContainerWindowWidth(root, windowSize, slotSize);
        var slotStyle = new ContainerSlotStyle(new Vector2(slotSize, slotSize),
            new Color32(139, 139, 139, 255), Color.white, 32f);

        float columnWidth = columns * slotStyle.Size.x + (columns - 1) * slotGap;
        float contentWidth = columnWidth * 2f + columnGap;
        root.sizeDelta = new Vector2(panelWidth, windowSize.y);
        float left = (panelWidth - contentWidth) * .5f;
        float right = left + columnWidth + columnGap;

        CreateSectionLabel(root, "Инвентарь", "Inventory", left, columnWidth, -34f);
        ContainerScrollGridView inventoryGrid = ContainerScrollGridView.Create(root,
            ContainerAddress.PlayerInventory, PlayerInventoryLayout.HotbarSlotCount,
            PlayerInventoryLayout.MainSlotCount, columns, 3, containers, actions, slotStyle);
        PlaceScroll(inventoryGrid, new Vector2(left, -topContentOffset));

        ContainerScrollGridView hotbar = ContainerScrollGridView.Create(root,
            ContainerAddress.PlayerInventory, 0, PlayerInventoryLayout.HotbarSlotCount,
            PlayerInventoryLayout.HotbarSlotCount, 1, containers, actions, slotStyle);
        float hotbarTop = -topContentOffset - ((RectTransform)inventoryGrid.transform).sizeDelta.y - hotbarGap;
        PlaceScroll(hotbar, new Vector2(left, hotbarTop));

        CreateSectionLabel(root, "Сундук", "Chest", right, columnWidth, -34f);
        ContainerScrollGridView chestGrid = ContainerScrollGridView.Create(root, chest.Address,
            0, chest.SlotCount, columns, 3, containers, actions, slotStyle);
        PlaceScroll(chestGrid, new Vector2(right, -topContentOffset));
    }

    private static float CalculateWideContainerWindowWidth(RectTransform root, Vector2 windowSize, float slotSize)
    {
        const float columnGap = 28f;
        const float slotGap = 4f;
        const float sidePadding = 36f;
        const float screenWidthFraction = .94f;
        int columns = PlayerInventoryLayout.HotbarSlotCount;
        float columnWidth = columns * slotSize + (columns - 1) * slotGap;
        float minimumPanelWidth = 2f * columnWidth + columnGap + 2f * sidePadding;

        Canvas canvas = root.GetComponentInParent<Canvas>();
        RectTransform canvasRect = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
        float availableWidth = canvasRect != null ? canvasRect.rect.width : windowSize.x;
        return Mathf.Max(minimumPanelWidth, availableWidth * screenWidthFraction);
    }

    private static void CreateSectionLabel(RectTransform root, string value, string english,
        float left, float width, float top)
    {
        TMP_Text label = CreateText(root, value, english);
        label.alignment = TextAlignmentOptions.Center;
        label.rectTransform.sizeDelta = new Vector2(width, label.rectTransform.sizeDelta.y);
        label.rectTransform.anchoredPosition = new Vector2(left, top);
    }

    public void SetFurnaceState(FurnaceStateEvent state)
    {
        if (Primary.Kind != ContainerKind.Furnace || Primary.Id != state.ContainerId) return;
        burnRemainingMs = Math.Max(0d, state.BurnRemainingMs); burnTotalMs = Math.Max(0d, state.BurnTotalMs);
        cookProgressMs = Math.Max(0d, state.CookProgressMs); cookTotalMs = Math.Max(0d, state.CookTotalMs);
        furnaceBurning = burnRemainingMs > 0d; furnaceCooking = furnaceBurning && cookTotalMs > 0d;
        furnaceStateReceivedAt = Time.unscaledTimeAsDouble;
        UpdateFurnaceMeters(0d);
    }

    private void Update()
    {
        if (Primary.Kind != ContainerKind.Furnace || furnaceStateReceivedAt <= 0d) return;
        UpdateFurnaceMeters(Math.Max(0d, Time.unscaledTimeAsDouble - furnaceStateReceivedAt) * 1000d);
    }

    private void UpdateFurnaceMeters(double elapsedMs)
    {
        double visualBurn = furnaceBurning ? Math.Max(0d, burnRemainingMs - elapsedMs) : burnRemainingMs;
        double visualCook = furnaceCooking ? Math.Min(cookTotalMs, cookProgressMs + elapsedMs) : cookProgressMs;
        if (burnProgress != null) burnProgress.fillAmount = burnTotalMs <= 0d ? 0f : Mathf.Clamp01((float)(visualBurn / burnTotalMs));
        if (cookProgress != null) cookProgress.fillAmount = cookTotalMs <= 0d ? 0f : Mathf.Clamp01((float)(visualCook / cookTotalMs));
    }

    private static void PlaceScroll(ContainerScrollGridView scroll, Vector2 position)
    {
        RectTransform rect = (RectTransform)scroll.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
    }

    private static TMPro.TMP_Text CreateText(Transform parent, string value, string english = null)
    {
        var label = ClientGameUiElementFactory.Create(parent, "Title", typeof(CanvasRenderer), typeof(TMPro.TextMeshProUGUI));
        RectTransform rect = (RectTransform)label.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(600f, 52f);
        TMPro.TMP_Text text = label.GetComponent<TMPro.TMP_Text>();
        text.text = value;
        LocalizedLabel.Bind(text, value, english);
        text.fontSize = 34f;
        text.color = Color.white;
        return text;
    }

    private void BuildFurnaceLayout(RectTransform root, Vector2 windowSize, ContainerCollection containers,
        IInventoryActions actions)
    {
        const float slotSize = 140f;
        const float columnGap = 112f;
        const float slotGap = 4f;
        const float hotbarGap = 12f;
        const float sidePadding = 36f;
        const float topContentOffset = 100f;
        const float progressIconWidth = 142f;
        const float progressIconHeight = 100f;
        const float progressGap = 12f;
        const float burnIconHeight = 82f;
        const float burnGap = 8f;
        int columns = PlayerInventoryLayout.HotbarSlotCount;
        var slotStyle = new ContainerSlotStyle(new Vector2(slotSize, slotSize),
            new Color32(139, 139, 139, 255), Color.white, 32f);
        float columnWidth = columns * slotSize + (columns - 1) * slotGap;
        float furnaceWidth = slotSize * 2f + progressIconWidth + progressGap * 2f;
        float panelWidth = sidePadding + columnWidth + columnGap + furnaceWidth + columnGap;
        root.sizeDelta = new Vector2(panelWidth, windowSize.y);
        float left = sidePadding;
        float right = left + columnWidth + columnGap;

        CreateSectionLabel(root, "Инвентарь", "Inventory", left, columnWidth, -34f);
        ContainerScrollGridView inventoryGrid = ContainerScrollGridView.Create(root,
            ContainerAddress.PlayerInventory, PlayerInventoryLayout.HotbarSlotCount,
            PlayerInventoryLayout.MainSlotCount, columns, 3, containers, actions, slotStyle);
        PlaceScroll(inventoryGrid, new Vector2(left, -topContentOffset));
        ContainerScrollGridView hotbar = ContainerScrollGridView.Create(root,
            ContainerAddress.PlayerInventory, 0, PlayerInventoryLayout.HotbarSlotCount,
            PlayerInventoryLayout.HotbarSlotCount, 1, containers, actions, slotStyle);
        float hotbarTop = -topContentOffset - ((RectTransform)inventoryGrid.transform).sizeDelta.y - hotbarGap;
        PlaceScroll(hotbar, new Vector2(left, hotbarTop));

        CreateSectionLabel(root, "Печь", "Furnace", right, furnaceWidth, -34f);
        float inputX = right;
        float progressX = inputX + slotSize + progressGap;
        float outputX = progressX + progressIconWidth + progressGap;
        float burnTop = -topContentOffset - slotSize - burnGap;
        float fuelTop = burnTop - burnIconHeight - burnGap;
        PlaceSlot(ContainerSlotFactory.Create(root, new ContainerSlotAddress(Primary, 0), containers, actions, slotStyle),
            new Vector2(inputX, -topContentOffset));
        PlaceSlot(ContainerSlotFactory.Create(root, new ContainerSlotAddress(Primary, 1), containers, actions, slotStyle),
            new Vector2(inputX, fuelTop));
        PlaceSlot(ContainerSlotFactory.Create(root, new ContainerSlotAddress(Primary, 2), containers, actions, slotStyle),
            new Vector2(outputX, -topContentOffset));
        if (!MinecraftGuiTheme.TryGetFurnaceSprites(out Sprite fire, out Sprite arrow)) return;
        cookProgress = CreateVanillaMeter(root, "CookProgress", arrow,
            new Vector2(progressX, -(topContentOffset + (slotSize - progressIconHeight) * .5f)),
            new Vector2(progressIconWidth, progressIconHeight),
            Image.FillMethod.Horizontal, 0);
        burnProgress = CreateVanillaMeter(root, "BurnProgress", fire,
            new Vector2(inputX + (slotSize - 54f) * .5f, burnTop),
            new Vector2(54f, burnIconHeight),
            Image.FillMethod.Vertical, 0);
    }

    private static void PlaceSlot(ContainerSlotView slot, Vector2 position)
    {
        RectTransform rect = (RectTransform)slot.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
    }

    private static Image CreateVanillaMeter(Transform parent, string name, Sprite sprite, Vector2 position, Vector2 size,
        Image.FillMethod method, int origin)
    {
        var root = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position; rect.sizeDelta = size;
        Image background = root.GetComponent<Image>();
        background.sprite = sprite; background.color = new Color(1f, 1f, 1f, .28f); background.preserveAspect = true;
        var fillObject = ClientGameUiElementFactory.Create(root.transform, "Fill", typeof(CanvasRenderer), typeof(Image));
        RectTransform fillRect = (RectTransform)fillObject.transform;
        fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one; fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
        Image fill = fillObject.GetComponent<Image>();
        fill.sprite = sprite; fill.color = Color.white; fill.type = Image.Type.Filled; fill.fillMethod = method; fill.fillOrigin = origin;
        fill.fillAmount = 0f; fill.preserveAspect = true;
        return fill;
    }
}

#endif
