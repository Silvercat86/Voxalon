#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Runtime Minecraft-style tooltip. Content is independent from scene objects.</summary>
public sealed class InfoPanel : MonoBehaviour
{
    private const float MaxWidth = 420f;
    private RectTransform panel;
    private TMP_Text title;
    private TMP_Text description;
    private Canvas canvas;
    private RectTransform shownItemAnchor;
    private InventorySlot selectedMobileSlot;
    private bool selectedTapMoveAllowed;
    private int shownFrame = -1;

    public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

    public void Initialize(Transform parent)
    {
        if (panel != null) return;
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        canvas = parent.GetComponentInParent<Canvas>();
        if (canvas == null) throw new InvalidOperationException("InfoPanel requires a canvas parent");

        var root = ClientGameUiElementFactory.Create(parent, "ItemInfoPanel", typeof(CanvasRenderer), typeof(Image));
        panel = (RectTransform)root.transform;
        panel.pivot = new Vector2(0f, 1f);
        Image border = root.GetComponent<Image>();
        MinecraftGuiTheme.ApplyWindow(border);
        border.pixelsPerUnitMultiplier = 0.4f;
        border.color = Color.white;
        border.raycastTarget = false;

        title = CreateLabel(panel, "Title", 26f, new Color32(255, 230, 135, 255));
        MinecraftTypography.ApplyStrong(title);
        title.alignment = TextAlignmentOptions.TopLeft;
        description = CreateLabel(panel, "Description", 20f, Color.white);
        MinecraftTypography.ApplyBody(description);
        description.alignment = TextAlignmentOptions.TopLeft;
        panel.gameObject.SetActive(false);
    }

    public void ShowItem(InventoryItem item, RectTransform anchor)
    {
        if (item == null || item.Item == Items.Empty || item.Count <= 0) { HideDescription(); return; }
        ResolveItemText(item.Item, out string itemTitle, out string itemDescription);
        if (item.Components?.Values != null)
        {
            itemTitle = ResolveComponentText(item.Components, ItemComponentKeys.CustomName,
                ItemComponentKeys.CustomNameEn, itemTitle, 80);
            itemDescription = ResolveComponentText(item.Components, ItemComponentKeys.Description,
                ItemComponentKeys.DescriptionEn, itemDescription, 512);
            string enchantments = ItemEnchantmentDescription.For(item.Components);
            if (!string.IsNullOrEmpty(enchantments) && !itemDescription.Contains(enchantments))
                itemDescription = string.IsNullOrEmpty(itemDescription)
                    ? enchantments : enchantments + "\n" + itemDescription;
        }
        Show(itemTitle, itemDescription, anchor, new Vector2(0f, -8f));
        shownItemAnchor = anchor;
    }

    public void BindSlot(InventorySlot slot, ContainerSlotView view, bool allowTapMove = true)
    {
        if (slot == null || view == null) return;
        RectTransform anchor = (RectTransform)view.transform;
        slot.PointerEntered += _ =>
        {
            if (!MobileGameplayControls.UsesTouchControls()) ShowItem(view.CurrentItem, anchor);
        };
        slot.PointerExited += _ =>
        {
            if (!MobileGameplayControls.UsesTouchControls()) HideDescription();
        };
        slot.Clicked += (_, button) =>
        {
            if (!MobileGameplayControls.UsesTouchControls() || button != PointerEventData.InputButton.Left)
                return;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            {
                HideDescription();
                return;
            }
            if (selectedMobileSlot != null && !selectedMobileSlot.isActiveAndEnabled)
                selectedMobileSlot = null;
            if (selectedMobileSlot == slot)
            {
                HideDescription();
                return;
            }
            if (selectedMobileSlot != null && selectedTapMoveAllowed && allowTapMove)
            {
                InventorySlot source = selectedMobileSlot;
                HideDescription();
                source.MoveTo(slot);
                return;
            }
            HideDescription();
            if (view.CurrentItem == null || view.CurrentItem.Item == Items.Empty ||
                view.CurrentItem.Count <= 0) return;
            ShowItem(view.CurrentItem, anchor);
            selectedMobileSlot = slot;
            selectedTapMoveAllowed = allowTapMove;
        };
        slot.DragStarted += _ => HideDescription();
        view.ItemChanged += _ =>
        {
            if (MobileGameplayControls.UsesTouchControls() &&
                (shownItemAnchor == anchor || selectedMobileSlot == slot))
                HideDescription();
        };
    }

    private void Update()
    {
        if (panel == null) return;
        if (!MobileGameplayControls.UsesTouchControls())
        {
            selectedMobileSlot = null;
            selectedTapMoveAllowed = false;
            return;
        }
        if ((!panel.gameObject.activeSelf && selectedMobileSlot == null) ||
            Time.frameCount == shownFrame) return;
        bool pointerBegan = false;
        Vector2 pointerPosition = Input.mousePosition;
        for (int index = 0; index < Input.touchCount; index++)
            if (Input.GetTouch(index).phase == TouchPhase.Began)
            {
                pointerBegan = true;
                pointerPosition = Input.GetTouch(index).position;
                break;
            }
        if (!pointerBegan) pointerBegan = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
        if (!pointerBegan) return;
        if (selectedMobileSlot != null && !PointerOverSlot(pointerPosition)) HideDescription();
        else HideVisual();
    }

    private static bool PointerOverSlot(Vector2 screenPosition)
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null) return false;
        var pointer = new PointerEventData(eventSystem) { position = screenPosition };
        var results = new List<RaycastResult>();
        eventSystem.RaycastAll(pointer, results);
        return results.Count > 0 && results[0].gameObject.GetComponentInParent<InventorySlot>() != null;
    }

    public void ShowDescription(string value, Vector3 worldPosition)
    {
        EnsureInitialized();
        title.text = string.Empty;
        description.text = value ?? string.Empty;
        Resize();
        bool placeLeft = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, worldPosition).x >=
            Screen.width * .5f;
        panel.pivot = new Vector2(placeLeft ? 1f : 0f, 1f);
        panel.position = worldPosition + new Vector3(placeLeft ? -12f : 12f, -8f, 0f);
        ClampToScreen();
        panel.SetAsLastSibling();
        panel.gameObject.SetActive(true);
        shownItemAnchor = null;
        selectedMobileSlot = null;
        selectedTapMoveAllowed = false;
        shownFrame = Time.frameCount;
    }

    public void ShowDescriptionAtSlotCorner(string value, RectTransform slotRect, Corner _, Vector2 cornerPadding)
    {
        if (slotRect == null) return;
        selectedMobileSlot = null;
        selectedTapMoveAllowed = false;
        Show(string.Empty, value, slotRect, cornerPadding);
    }

    public void HideDescription()
    {
        HideVisual();
        selectedMobileSlot = null;
        selectedTapMoveAllowed = false;
    }

    private void HideVisual()
    {
        if (panel != null) panel.gameObject.SetActive(false);
        shownItemAnchor = null;
    }

    public void ShowName(string value, Vector3 worldPosition) => ShowDescription(value, worldPosition);
    public void HideName() => HideDescription();

    private void Show(string heading, string body, RectTransform anchor, Vector2 offset)
    {
        if (anchor == null) return;
        EnsureInitialized();
        title.text = heading ?? string.Empty;
        description.text = body ?? string.Empty;
        Resize();
        Vector3[] corners = new Vector3[4];
        anchor.GetWorldCorners(corners);
        bool placeLeft = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,
            (corners[1] + corners[2]) * .5f).x >= Screen.width * .5f;
        panel.pivot = new Vector2(placeLeft ? 1f : 0f, 1f);
        panel.position = (placeLeft ? corners[1] : corners[2]) +
            new Vector3(placeLeft ? -offset.x : offset.x, offset.y, 0f);
        ClampToScreen();
        panel.SetAsLastSibling();
        panel.gameObject.SetActive(true);
        shownFrame = Time.frameCount;
    }

    private void Resize()
    {
        title.gameObject.SetActive(!string.IsNullOrWhiteSpace(title.text));
        description.gameObject.SetActive(!string.IsNullOrWhiteSpace(description.text));
        Canvas.ForceUpdateCanvases();
        float contentWidth = Mathf.Min(MaxWidth, Mathf.Max(title.GetPreferredValues(title.text).x,
            description.GetPreferredValues(description.text).x));
        contentWidth = Mathf.Max(120f, contentWidth);
        float titleHeight = title.gameObject.activeSelf ? title.GetPreferredValues(title.text, contentWidth, 0f).y + 6f : 0f;
        float bodyHeight = description.gameObject.activeSelf
            ? description.GetPreferredValues(description.text, contentWidth, 0f).y : 0f;
        panel.sizeDelta = new Vector2(contentWidth + 32f, titleHeight + bodyHeight + 28f);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(1f, 1f);
        title.rectTransform.pivot = new Vector2(0f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(16f, -14f);
        title.rectTransform.sizeDelta = new Vector2(-32f, titleHeight);
        description.rectTransform.anchorMin = new Vector2(0f, 1f);
        description.rectTransform.anchorMax = new Vector2(1f, 1f);
        description.rectTransform.pivot = new Vector2(0f, 1f);
        description.rectTransform.anchoredPosition = new Vector2(16f, -14f - titleHeight);
        description.rectTransform.sizeDelta = new Vector2(-32f, bodyHeight);
    }

    private void ClampToScreen()
    {
        Vector3 screen = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, panel.position);
        Vector3 scale = panel.lossyScale;
        Vector2 size = Vector2.Scale(panel.rect.size,
            new Vector2(Mathf.Abs(scale.x), Mathf.Abs(scale.y)));
        float minX = size.x * panel.pivot.x + 4f;
        float maxX = Screen.width - size.x * (1f - panel.pivot.x) - 4f;
        float minY = size.y * panel.pivot.y + 4f;
        float maxY = Screen.height - size.y * (1f - panel.pivot.y) - 4f;
        screen.x = minX <= maxX ? Mathf.Clamp(screen.x, minX, maxX) : (minX + maxX) * .5f;
        screen.y = minY <= maxY ? Mathf.Clamp(screen.y, minY, maxY) : (minY + maxY) * .5f;
        RectTransform parent = panel.parent as RectTransform;
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle(parent, screen, canvas.worldCamera, out Vector3 world))
            panel.position = world;
    }

    private void EnsureInitialized()
    {
        if (panel == null) Initialize(transform);
    }

    private static TMP_Text CreateLabel(Transform parent, string name, float fontSize, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.fontSize = fontSize;
        text.color = color;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private static void ResolveItemText(Items item, out string heading, out string body)
    {
        body = string.Empty;
        if (ItemRegistry.Types.TryGetValue(item, out ItemType itemType))
        {
            heading = GameLocalization.ItemName(itemType.NameRu, itemType.NameEn);
            return;
        }
        if (BlockRegistry.Types.TryGetValue(item, out BlockType blockType))
        {
            heading = GameLocalization.ItemName(blockType.NameRu, blockType.NameEn);
            return;
        }
        heading = item.ToString();
    }

    private static string ResolveComponentText(ItemComponents components, string russianKey, string englishKey,
        string fallback, int limit)
    {
        string ru = ReadString(components, russianKey);
        string en = ReadString(components, englishKey);
        if (string.IsNullOrWhiteSpace(ru) && string.IsNullOrWhiteSpace(en)) return fallback;
        string value = GameLocalization.Select(ru, en);
        return value.Length > limit ? value.Substring(0, limit) : value;
    }

    private static string ReadString(ItemComponents components, string key)
    {
        return components?.Values != null && components.Values.TryGetValue(key, out ItemTagValue tag) &&
            tag?.Type == ItemTagType.String ? tag.StringValue : null;
    }
}

#endif
