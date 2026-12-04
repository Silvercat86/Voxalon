#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Allow-listed catalog/details template driven only by a ServerUiWindow model.</summary>
public sealed class ServerCatalogView : MonoBehaviour, IServerUiView
{
    private IServerUiSession session;
    private IInventorySession inventory;
    private ServerUiWindow window;
    private RectTransform root;
    private RectTransform gridContent;
    private RectTransform fieldsContent;
    private RectTransform actionRoot;
    private TMP_Text title;
    private TMP_Text summary;
    private RectTransform coinBadge;
    private TMP_Text coinBalance;
    private float headerGridWidth;
    private TMP_Text itemName;
    private TMP_Text inventoryCountText;
    private RawImage itemIcon;
    private ServerUiItem selected;
    private readonly List<TMP_Text> fieldRows = new List<TMP_Text>();
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private float gridCellSize = 118f;
    private float gridStride = 128f;

    public string WindowId => window?.Id ?? string.Empty;
    public bool IsOpen => root != null && root.gameObject.activeSelf;
    public RectTransform WindowRect => root;

    public void Initialize(Transform parent, IServerUiSession actions, IInventorySession inventorySource,
        ServerUiWindow initialWindow)
    {
        if (root != null) return;
        session = actions ?? throw new ArgumentNullException(nameof(actions));
        inventory = inventorySource ?? throw new ArgumentNullException(nameof(inventorySource));
        window = initialWindow ?? throw new ArgumentNullException(nameof(initialWindow));
        Vector2 windowSize = ResolveSize(window.Size);
        root = CreatePanel(parent, "ServerUi_" + window.Id, windowSize);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
        root.anchoredPosition = Vector2.zero;

        const float outerMargin = 42f;
        const float sideMargin = outerMargin;
        const float contentTop = 112f;
        const float bottomMargin = outerMargin;
        const float columnGap = 38f;
        float contentHeight = windowSize.y - contentTop - bottomMargin;
        float availableWidth = windowSize.x - sideMargin * 2f - columnGap;
        float gridWidth = Mathf.Floor(availableWidth * .47f);
        float detailWidth = availableWidth - gridWidth;
        headerGridWidth = gridWidth;

        title = CreateText(root, "Title", 34f, TextAlignmentOptions.TopLeft);
        MinecraftTypography.ApplyStrong(title);
        Place(title.rectTransform, new Vector2(sideMargin + 2f, -34f), new Vector2(gridWidth - 4f, 42f));
        summary = CreateText(root, "Summary", 21f, TextAlignmentOptions.TopLeft);
        summary.textWrappingMode = TextWrappingModes.NoWrap;
        summary.overflowMode = TextOverflowModes.Ellipsis;
        Place(summary.rectTransform, new Vector2(sideMargin, -78f), new Vector2(gridWidth, 30f));
        const float coinBadgeWidth = 220f;
        coinBadge = CreateButtonSurface(root, "CoinBadge", new Vector2(coinBadgeWidth, 54f));
        MinecraftGuiTheme.ApplyPressedButtonSurface(coinBadge.GetComponent<Image>());
        Place(coinBadge, new Vector2(sideMargin + gridWidth - coinBadgeWidth, -outerMargin),
            new Vector2(coinBadgeWidth, 54f));
        var iconObject = ClientGameUiElementFactory.Create(coinBadge, "GoldCoin", typeof(CanvasRenderer), typeof(Image));
        RectTransform iconRect = (RectTransform)iconObject.transform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, .5f);
        iconRect.pivot = new Vector2(0f, .5f);
        iconRect.anchoredPosition = new Vector2(10f, 0f);
        iconRect.sizeDelta = new Vector2(40f, 40f);
        Image icon = iconObject.GetComponent<Image>();
        icon.sprite = MinecraftGuiTheme.GetGoldCoinSprite();
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        coinBalance = CreateText(coinBadge, "CoinBalance", 40f, TextAlignmentOptions.MidlineLeft);
        MinecraftTypography.ApplyStrong(coinBalance);
        coinBalance.enableAutoSizing = true;
        coinBalance.fontSizeMin = 16f;
        coinBalance.fontSizeMax = 40f;
        coinBalance.textWrappingMode = TextWrappingModes.NoWrap;
        coinBalance.overflowMode = TextOverflowModes.Ellipsis;
        Place(coinBalance.rectTransform, new Vector2(58f, -6f), new Vector2(coinBadgeWidth - 68f, 42f));
        BuildGrid(root, new Vector2(sideMargin, -contentTop), new Vector2(gridWidth, contentHeight));
        BuildDetails(root, new Vector2(sideMargin + gridWidth + columnGap, -contentTop),
            new Vector2(detailWidth, contentHeight), bottomMargin);
        bindings.Bind(() => inventory.SlotChanged += OnInventorySlotChanged,
            () => inventory.SlotChanged -= OnInventorySlotChanged);
        bindings.Bind(() => GameLocalization.Changed += OnLanguageChanged,
            () => GameLocalization.Changed -= OnLanguageChanged);
        Apply(window);
        root.gameObject.SetActive(false);
    }

    public void Apply(ServerUiWindow next)
    {
        if (next == null || root == null || !string.Equals(next.Id, window.Id, StringComparison.Ordinal)) return;
        string selectedKey = selected?.Key;
        window = next;
        selected = null;
        foreach (ServerUiItem item in window.Items)
        {
            if (item.IsEmpty) continue;
            if (selected == null) selected = item;
            if (item.Key == selectedKey) { selected = item; break; }
        }
        title.text = window.Title;
        summary.text = window.Summary;
        bool isShop = window.Id == "shop.buy" || window.Id == "shop.sell";
        summary.gameObject.SetActive(!isShop);
        coinBadge.gameObject.SetActive(isShop);
        title.rectTransform.sizeDelta = new Vector2(headerGridWidth - (isShop ? 240f : 4f), 42f);
        if (isShop) coinBalance.text = session.Coins.ToString();
        RebuildGrid();
        RefreshDetails();
    }

    private void OnLanguageChanged()
    {
        if (window != null) Apply(window);
    }

    public void Open()
    {
        if (root == null) return;
        root.gameObject.SetActive(true);
        RefreshDetails();
    }

    public void Close()
    {
        if (root != null) root.gameObject.SetActive(false);
    }

    private void BuildGrid(Transform parent, Vector2 position, Vector2 size)
    {
        var scrollObject = ClientGameUiElementFactory.Create(parent, "CatalogGrid", typeof(Image), typeof(ScrollRect));
        RectTransform scroll = (RectTransform)scrollObject.transform;
        Place(scroll, position, size);
        scroll.GetComponent<Image>().color = new Color(0f, 0f, 0f, .24f);

        var viewportObject = ClientGameUiElementFactory.Create(scroll, "Viewport", typeof(Image), typeof(Mask));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        Stretch(viewport);
        viewport.GetComponent<Image>().color = Color.white;
        viewport.GetComponent<Mask>().showMaskGraphic = false;

        var contentObject = ClientGameUiElementFactory.Create(viewport, "Content", typeof(GridLayoutGroup));
        gridContent = (RectTransform)contentObject.transform;
        gridContent.anchorMin = new Vector2(0f, 1f);
        gridContent.anchorMax = new Vector2(1f, 1f);
        gridContent.pivot = new Vector2(.5f, 1f);
        GridLayoutGroup grid = contentObject.GetComponent<GridLayoutGroup>();
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 4;
        gridCellSize = Mathf.Floor((size.x - 50f) / 4f);
        gridStride = gridCellSize + 10f;
        grid.cellSize = new Vector2(gridCellSize, gridCellSize);
        grid.spacing = new Vector2(10f, 10f);
        grid.padding = new RectOffset(10, 10, 10, 10);

        ScrollRect scrollRect = scroll.GetComponent<ScrollRect>();
        scrollRect.viewport = viewport;
        scrollRect.content = gridContent;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 32f;
    }

    private void BuildDetails(Transform parent, Vector2 position, Vector2 size, float outerInset)
    {
        RectTransform detail = CreatePanel(parent, "Details", size);
        Place(detail, position, size);
        detail.GetComponent<Image>().pixelsPerUnitMultiplier = .3f;
        const float detailInset = 35f;
        const float headerBottom = -117f;
        const float actionHeight = 74f;
        float innerWidth = size.x - detailInset * 2f;
        float headerTop = -outerInset - detail.anchoredPosition.y;
        float headerHeight = headerTop - headerBottom;
        Button header = MinecraftButtonFactory.Create(detail, "SelectedItemHeader", null,
            string.Empty, null, new Vector2(size.x, headerHeight));
        RectTransform headerRect = (RectTransform)header.transform;
        Place(headerRect, new Vector2(0f, headerTop), new Vector2(size.x, headerHeight));
        Image headerImage = header.GetComponent<Image>();
        headerImage.raycastTarget = false;
        SpriteState headerSprites = header.spriteState;
        headerSprites.disabledSprite = headerImage.sprite;
        header.spriteState = headerSprites;
        header.interactable = false;

        RectTransform itemCell = CreateSlot(headerRect, "SelectedItemCell",
            new Vector2(29f, -(headerHeight - 94f) * .5f), 94f);
        itemIcon = CreateIcon(itemCell, "ItemIcon", new Vector2(12f, -12f), new Vector2(70f, 70f));
        itemName = CreateText(headerRect, "ItemName", 30f, TextAlignmentOptions.Center);
        itemName.textWrappingMode = TextWrappingModes.Normal;
        itemName.enableAutoSizing = true;
        itemName.fontSizeMin = 18f;
        itemName.fontSizeMax = 30f;
        MinecraftTypography.ApplyStrong(itemName);
        Place(itemName.rectTransform, new Vector2(155f, -34f),
            new Vector2(size.x - 179f, headerHeight - 68f));

        float actionTop = -size.y + detailInset + actionHeight;
        float fieldsTop = headerBottom - detailInset;
        float fieldsHeight = fieldsTop - (actionTop + detailInset);
        RectTransform fieldsPanel = CreateButtonSurface(detail, "Fields", new Vector2(innerWidth, fieldsHeight));
        Place(fieldsPanel, new Vector2(detailInset, fieldsTop), new Vector2(innerWidth, fieldsHeight));
        var fieldsObject = ClientGameUiElementFactory.Create(root, "FieldRows");
        fieldsContent = (RectTransform)fieldsObject.transform;
        fieldsContent.SetParent(fieldsPanel, false);
        Place(fieldsContent, new Vector2(24f, -24f), new Vector2(innerWidth - 48f, fieldsHeight - 48f));
        inventoryCountText = CreateText(fieldsContent, "InventoryCount", 32f,
            TextAlignmentOptions.MidlineLeft);
        inventoryCountText.textWrappingMode = TextWrappingModes.NoWrap;
        inventoryCountText.overflowMode = TextOverflowModes.Ellipsis;

        var actionsObject = ClientGameUiElementFactory.Create(root, "Actions");
        actionRoot = (RectTransform)actionsObject.transform;
        actionRoot.SetParent(detail, false);
        Place(actionRoot, new Vector2(detailInset, actionTop), new Vector2(innerWidth, actionHeight));
    }

    private void RebuildGrid()
    {
        foreach (Transform child in gridContent) Destroy(child.gameObject);
        foreach (ServerUiItem item in window.Items)
        {
            ServerUiItem captured = item;
            Button button = MinecraftButtonFactory.Create(gridContent, "Item_" + item.Key,
                item.IsEmpty ? null : () => Select(captured), string.Empty, null,
                new Vector2(gridCellSize, gridCellSize));
            if (item.IsEmpty)
            {
                button.interactable = false;
                continue;
            }
            float iconSize = Mathf.Floor(gridCellSize * .73f);
            float offset = Mathf.Floor((gridCellSize - iconSize) * .5f);
            RawImage icon = CreateIcon(button.transform, "Icon", new Vector2(offset, -offset),
                new Vector2(iconSize, iconSize));
            MinecraftItemGraphic.Apply(icon, (Items)item.ItemId, item.Components, Color.white);
        }
        int rows = Mathf.Max(1, Mathf.CeilToInt(window.Items.Count / 4f));
        gridContent.sizeDelta = new Vector2(0f, rows * gridStride + 20f);
    }

    private void Select(ServerUiItem item)
    {
        if (item == null || item.IsEmpty) return;
        selected = item;
        RefreshDetails();
    }

    private void RefreshDetails()
    {
        foreach (Transform child in actionRoot) Destroy(child.gameObject);
        if (selected == null)
        {
            itemName.text = GameLocalization.Select("Нет доступных элементов", "No items available");
            foreach (TMP_Text row in fieldRows) row.gameObject.SetActive(false);
            inventoryCountText.text = string.Empty;
            MinecraftItemGraphic.Clear(itemIcon);
            return;
        }
        itemIcon.enabled = true;
        itemName.text = string.IsNullOrWhiteSpace(selected.Title)
            ? Crafting.GetItemName((Items)selected.ItemId)
            : selected.Title;
        MinecraftItemGraphic.Apply(itemIcon, (Items)selected.ItemId, selected.Components, Color.white);
        int available = CountInInventory(selected);
        RefreshFields(available);
        BuildActions(available);
    }

    private void RefreshFields(int available)
    {
        ServerUiField inventoryField = null;
        int regularCount = 0;
        int regularAreas = 0;
        foreach (ServerUiField field in selected.Fields)
        {
            if (field.Source == "inventory_count" && inventoryField == null) inventoryField = field;
            else
            {
                regularCount++;
                regularAreas += FieldAreas(field);
            }
        }

        int areaCount = Mathf.Max(4, regularAreas) + 1;
        float areaHeight = fieldsContent.rect.height / areaCount;
        float fontSize = Mathf.Clamp(areaHeight * .7f, 14f, 32f);
        while (fieldRows.Count < regularCount)
        {
            TMP_Text row = CreateText(fieldsContent, "Field_" + fieldRows.Count, fontSize,
                TextAlignmentOptions.MidlineLeft);
            row.textWrappingMode = TextWrappingModes.NoWrap;
            row.overflowMode = TextOverflowModes.Ellipsis;
            fieldRows.Add(row);
        }

        int rowIndex = 0;
        int usedAreas = 0;
        foreach (ServerUiField field in selected.Fields)
        {
            if (ReferenceEquals(field, inventoryField)) continue;
            TMP_Text row = fieldRows[rowIndex];
            row.gameObject.SetActive(true);
            row.fontSize = fontSize;
            row.fontSizeMin = 14f;
            row.fontSizeMax = fontSize;
            row.enableAutoSizing = true;
            row.text = string.IsNullOrEmpty(field.Label) ? field.Value : field.Label + ": " + field.Value;
            int rowAreas = FieldAreas(field);
            row.textWrappingMode = rowAreas > 1 ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            Place(row.rectTransform, new Vector2(0f, -usedAreas * areaHeight),
                new Vector2(fieldsContent.rect.width, rowAreas * areaHeight));
            usedAreas += rowAreas;
            rowIndex++;
        }
        for (; rowIndex < fieldRows.Count; rowIndex++) fieldRows[rowIndex].gameObject.SetActive(false);

        inventoryCountText.fontSize = fontSize;
        inventoryCountText.text = inventoryField == null ? string.Empty :
            inventoryField.Label + ": " + available;
        Place(inventoryCountText.rectTransform, new Vector2(0f, -(areaCount - 1) * areaHeight),
            new Vector2(fieldsContent.rect.width, areaHeight));
    }

    private static int FieldAreas(ServerUiField field)
    {
        int length = (field.Label?.Length ?? 0) + (field.Value?.Length ?? 0) + 2;
        return Mathf.Max(1, Mathf.CeilToInt(length / 36f));
    }

    private void BuildActions(int available)
    {
        int count = Mathf.Min(4, selected.Actions.Count);
        if (count == 0) return;
        const float gap = 12f;
        float width = (actionRoot.rect.width - gap * (count - 1)) / count;
        for (int index = 0; index < count; index++)
        {
            ServerUiAction action = selected.Actions[index];
            Button button = MinecraftButtonFactory.Create(actionRoot, "Action_" + action.Id,
                () => Invoke(action), action.Text, null, new Vector2(width, actionRoot.rect.height));
            Place((RectTransform)button.transform, new Vector2(index * (width + gap), 0f),
                new Vector2(width, actionRoot.rect.height));
            TMP_Text buttonText = button.GetComponentInChildren<TMP_Text>();
            if (buttonText != null) buttonText.fontSize = Mathf.Min(28f, width * .16f);
            button.interactable = action.Enabled && available >= action.RequiredItemCount;
        }
    }

    private void Invoke(ServerUiAction action)
    {
        if (selected == null) return;
        session.InvokeServerUiAction(window.Id, window.Revision, action.Id, selected.Key);
    }

    private void OnInventorySlotChanged(int slot, InventorySlotState state)
    {
        if (IsOpen) RefreshDetails();
    }

    private int CountInInventory(ServerUiItem item)
    {
        int total = 0;
        for (int slot = 0; slot < inventory.SlotCount; slot++)
        {
            InventorySlotState value = inventory.GetSlot(slot);
            if (value.ItemId != item.ItemId) continue;
            if (item.Components != null &&
                !(inventory.GetSlotComponents(slot)?.ContentEquals(item.Components) ?? false)) continue;
            total += value.Count;
        }
        return total;
    }

    private static Vector2 ResolveSize(string size) => UiWindowCatalog.Get("inventory").Size;

    private static RectTransform CreatePanel(Transform parent, string name, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        rect.sizeDelta = size;
        MinecraftGuiTheme.ApplyWindow(value.GetComponent<Image>());
        return rect;
    }

    private static RectTransform CreateButtonSurface(Transform parent, string name, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        rect.sizeDelta = size;
        Image image = value.GetComponent<Image>();
        MinecraftGuiTheme.ApplyButtonSurface(image);
        image.raycastTarget = false;
        return rect;
    }

    private static RectTransform CreateSlot(Transform parent, string name, Vector2 position, float size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        Place(rect, position, new Vector2(size, size));
        Image image = value.GetComponent<Image>();
        MinecraftGuiTheme.ApplySlot(image);
        image.raycastTarget = false;
        return rect;
    }

    private static RawImage CreateIcon(Transform parent, string name, Vector2 position, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(RawImage));
        RectTransform rect = (RectTransform)value.transform;
        Place(rect, position, size);
        value.GetComponent<RawImage>().raycastTarget = false;
        return value.GetComponent<RawImage>();
    }

    private static TMP_Text CreateText(Transform parent, string name, float size, TextAlignmentOptions alignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.fontSize = size;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void OnDestroy()
    {
        bindings.Dispose();
    }
}
#endif
