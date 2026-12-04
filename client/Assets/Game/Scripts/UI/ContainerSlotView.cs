#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class ContainerSlotView : MonoBehaviour
{
    public event Action<ContainerSlotView> ItemChanged;
    private ContainerCollection containers;
    private ItemContainerModel container;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private ClientGameUiBindingScope containerBindings;
    private RawImage itemImage;
    private TMP_Text countText;
    private Image emptyEquipmentPlaceholder;

    public ContainerSlotAddress Address { get; private set; }
    public bool IsBound => container != null;
    public InventoryItem CurrentItem { get; private set; }

    public void Initialize(ContainerSlotAddress address, ContainerCollection source, IInventoryActions commandSink,
        RawImage image, TMP_Text count, Image equipmentPlaceholder = null)
    {
        if (address.Slot < 0) throw new ArgumentOutOfRangeException(nameof(address));
        Address = address;
        containers = source ?? throw new ArgumentNullException(nameof(source));
        _ = commandSink ?? throw new ArgumentNullException(nameof(commandSink));
        itemImage = image ?? throw new ArgumentNullException(nameof(image));
        countText = count ?? throw new ArgumentNullException(nameof(count));
        emptyEquipmentPlaceholder = equipmentPlaceholder;
        bindings.Bind(() => containers.ContainerOpened += OnContainerOpened,
            () => containers.ContainerOpened -= OnContainerOpened);
        bindings.Bind(() => containers.ContainerClosed += OnContainerClosed,
            () => containers.ContainerClosed -= OnContainerClosed);
        if (containers.TryGet(Address.Container, out ItemContainerModel opened)) Bind(opened);
        else Render(null);
    }

    private void Bind(ItemContainerModel value)
    {
        Unbind();
        if (value == null || Address.Slot >= value.SlotCount) { Render(null); return; }
        container = value;
        containerBindings = new ClientGameUiBindingScope();
        containerBindings.Bind(() => container.SlotChanged += OnSlotChanged,
            () => container.SlotChanged -= OnSlotChanged);
        containerBindings.Bind(() => container.SnapshotApplied += OnSnapshotApplied,
            () => container.SnapshotApplied -= OnSnapshotApplied);
        Render(container.GetItem(Address.Slot));
    }

    private void Unbind()
    {
        containerBindings?.Dispose();
        containerBindings = null;
        container = null;
    }

    private void OnContainerOpened(ItemContainerModel value)
    {
        if (value.Address.Equals(Address.Container)) Bind(value);
    }

    private void OnContainerClosed(ContainerAddress address)
    {
        if (!address.Equals(Address.Container)) return;
        Unbind();
        Render(null);
    }

    private void OnSlotChanged(ItemContainerModel value, int slot)
    {
        if (slot == Address.Slot) Render(value.GetItem(slot));
    }

    private void OnSnapshotApplied(ItemContainerModel value) => Render(value.GetItem(Address.Slot));

    private void Render(InventoryItem item)
    {
        bool changed = !SameItem(CurrentItem, item);
        CurrentItem = item;
        bool empty = item == null || item.Item == Items.Empty || item.Count <= 0;
        if (emptyEquipmentPlaceholder != null) emptyEquipmentPlaceholder.enabled = empty;
        if (empty) MinecraftItemGraphic.Clear(itemImage);
        else MinecraftItemGraphic.Apply(itemImage, item, Color.white);
        countText.text = !empty && item.Count > 1 ? item.Count.ToString() : string.Empty;
        if (changed) ItemChanged?.Invoke(this);
    }

    private static bool SameItem(InventoryItem left, InventoryItem right)
    {
        bool leftEmpty = left == null || left.Item == Items.Empty || left.Count <= 0;
        bool rightEmpty = right == null || right.Item == Items.Empty || right.Count <= 0;
        if (leftEmpty || rightEmpty) return leftEmpty == rightEmpty;
        if (left.Item != right.Item || left.Count != right.Count) return false;
        ItemComponents leftComponents = left.Components;
        ItemComponents rightComponents = right.Components;
        if (leftComponents == null || leftComponents.Values.Count == 0)
            return rightComponents == null || rightComponents.Values.Count == 0;
        return rightComponents != null && leftComponents.ContentEquals(rightComponents);
    }

    private void OnDestroy()
    {
        Unbind();
        bindings.Dispose();
    }
}

public readonly struct ContainerSlotStyle
{
    public readonly Vector2 Size;
    public readonly Color Background;
    public readonly Color CountColor;
    public readonly float CountFontSize;
    public readonly bool DrawBackground;
    public readonly float IconScale;
    public readonly Vector2 IconOffset;
    public readonly bool CountOnIcon;
    public readonly float CountExpansion;

    public ContainerSlotStyle(Vector2 size, Color background, Color countColor, float countFontSize = 16f,
        bool drawBackground = true, float iconScale = 0.8f, Vector2? iconOffset = null,
        bool countOnIcon = true, float countExpansion = 10f)
    {
        Size = size;
        Background = background;
        CountColor = countColor;
        CountFontSize = countFontSize;
        DrawBackground = drawBackground;
        IconScale = iconScale;
        IconOffset = iconOffset ?? Vector2.zero;
        CountOnIcon = countOnIcon;
        CountExpansion = countExpansion;
    }

    public static ContainerSlotStyle Minecraft => new ContainerSlotStyle(
        new Vector2(150f, 150f), new Color32(139, 139, 139, 255), Color.white, 32f);

    public static ContainerSlotStyle MinecraftOverlay => new ContainerSlotStyle(
        new Vector2(150f, 150f), Color.clear, Color.white, 32f, false);

    public static ContainerSlotStyle MinecraftToolbelt => new ContainerSlotStyle(
        new Vector2(150f, 150f), Color.clear, Color.white, 32f, false, 0.7f, new Vector2(0f, 7.5f), true);
}

public static class ContainerSlotFactory
{
    public static ContainerSlotView Create(Transform parent, ContainerSlotAddress address,
        ContainerCollection containers, IInventoryActions actions, ContainerSlotStyle? style = null)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        ContainerSlotStyle appearance = style ?? ContainerSlotStyle.Minecraft;
        var root = ClientGameUiElementFactory.Create(parent,
            $"Slot_{address.Container.Kind}_{address.Container.Id}_{address.Slot}",
            typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        RectTransform rect = (RectTransform)root.transform;
        rect.sizeDelta = appearance.Size;
        Image background = root.GetComponent<Image>();
        background.color = appearance.Background;
        if (appearance.DrawBackground) MinecraftGuiTheme.ApplySlot(background);

        Image equipmentPlaceholder = null;
        if (address.Container.Kind == ContainerKind.PlayerEquipment)
        {
            Sprite placeholderSprite = MinecraftGuiTheme.GetEquipmentPlaceholderSprite(address.Slot);
            if (placeholderSprite != null)
            {
                var placeholderObject = ClientGameUiElementFactory.Create(rect, "EmptyEquipmentPlaceholder",
                    typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
                RectTransform placeholderRect = (RectTransform)placeholderObject.transform;
                placeholderRect.anchorMin = placeholderRect.anchorMax = placeholderRect.pivot = new Vector2(0.5f, 0.5f);
                placeholderRect.anchoredPosition = appearance.IconOffset;
                placeholderRect.sizeDelta = appearance.Size * appearance.IconScale;
                equipmentPlaceholder = placeholderObject.GetComponent<UnityEngine.UI.Image>();
                equipmentPlaceholder.sprite = placeholderSprite;
                equipmentPlaceholder.preserveAspect = true;
                equipmentPlaceholder.raycastTarget = false;
            }
        }

        var iconObject = ClientGameUiElementFactory.Create(rect, "Material", typeof(CanvasRenderer), typeof(RawImage));
        RectTransform iconRect = (RectTransform)iconObject.transform;
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = appearance.IconOffset;
        iconRect.sizeDelta = appearance.Size * appearance.IconScale;
        RawImage icon = iconObject.GetComponent<RawImage>();
        icon.raycastTarget = false;

        var countObject = ClientGameUiElementFactory.Create(rect, "Amount", typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform countRect = (RectTransform)countObject.transform;
        if (appearance.CountOnIcon)
        {
            countRect.anchorMin = countRect.anchorMax = countRect.pivot = new Vector2(0.5f, 0.5f);
            countRect.anchoredPosition = appearance.IconOffset;
            countRect.sizeDelta = appearance.Size * appearance.IconScale + Vector2.one * appearance.CountExpansion;
        }
        else
        {
            countRect.anchorMin = Vector2.zero;
            countRect.anchorMax = Vector2.one;
            countRect.offsetMin = new Vector2(2f, 1f);
            countRect.offsetMax = new Vector2(-3f, -1f);
        }
        TMP_Text count = countObject.GetComponent<TMP_Text>();
        count.raycastTarget = false;
        count.alignment = TextAlignmentOptions.BottomRight;
        count.fontSize = appearance.CountFontSize;
        count.color = appearance.CountColor;

        InventorySlot inventorySlot = root.AddComponent<InventorySlot>();
        inventorySlot.Configure(address, actions, containers, icon, count);
        ContainerSlotView view = root.AddComponent<ContainerSlotView>();
        view.Initialize(address, containers, actions, icon, count, equipmentPlaceholder);
        return view;
    }
}

#endif
