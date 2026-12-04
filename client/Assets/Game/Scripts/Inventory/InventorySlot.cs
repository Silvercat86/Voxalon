#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>A generated container slot view/input adapter. It knows only its address and command sink.</summary>
public sealed class InventorySlot : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler,
    IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    public event Action<InventorySlot, PointerEventData.InputButton> Clicked;
    public event Action<InventorySlot> PointerEntered;
    public event Action<InventorySlot> PointerExited;
    public event Action<InventorySlot> DragStarted;
    public RawImage ItemImage { get; private set; }
    public TMP_Text ItemCountText { get; private set; }
    public ContainerSlotAddress Address { get; private set; }
    public bool IsConfigured { get; private set; }

    private IInventoryActions actions;
    private ContainerCollection containers;
    private CanvasGroup canvasGroup;
    private Transform dragLayer;
    private Transform originalImageParent;
    private Transform originalTextParent;
    private Vector3 originalImagePosition;
    private Vector3 originalTextPosition;
    private bool dragActive;

    public void Configure(ContainerSlotAddress address, IInventoryActions commandSink, ContainerCollection source,
        RawImage itemImage, TMP_Text countText)
    {
        if (address.Slot < 0) throw new ArgumentOutOfRangeException(nameof(address));
        Address = address;
        actions = commandSink ?? throw new ArgumentNullException(nameof(commandSink));
        containers = source ?? throw new ArgumentNullException(nameof(source));
        ItemImage = itemImage ?? throw new ArgumentNullException(nameof(itemImage));
        ItemCountText = countText ?? throw new ArgumentNullException(nameof(countText));
        IsConfigured = true;
    }

    public bool TryGetContainerAddress(out ContainerSlotAddress address)
    {
        address = Address;
        return IsConfigured;
    }

    private void Start()
    {
        if (!IsConfigured) { enabled = false; Debug.LogError($"Unconfigured inventory slot: {name}", this); return; }
        originalImagePosition = ItemImage.rectTransform.localPosition;
        originalTextPosition = ItemCountText.rectTransform.localPosition;
        originalImageParent = ItemImage.transform.parent;
        originalTextParent = ItemCountText.transform.parent;
        canvasGroup = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();

        Canvas owner = GetComponentInParent<Canvas>();
        Transform parent = owner != null ? owner.transform : transform.root;
        dragLayer = parent.Find("DragLayer");
        if (dragLayer == null)
        {
            ClientGameUiService ui = parent.GetComponentInParent<ClientGameUiService>();
            if (ui == null) throw new InvalidOperationException("Inventory slots require a Game.UI layer");
            dragLayer = ui.EnsureOverlayCanvas(parent, "DragLayer", 1000);
        }
        MinecraftItemGraphic.PrepareForCanvas(ItemImage, dragLayer.GetComponent<Canvas>());
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!IsConfigured || eventData.dragging) return;
        Clicked?.Invoke(this, eventData.button);
        if (!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift)) return;
        ContainerAddress destination = FindQuickMoveDestination();
        if (destination.Equals(Address.Container) || !TryRevision(Address.Container, out uint sourceRevision) ||
            !TryRevision(destination, out uint destinationRevision)) return;
        actions.MoveItem(new ContainerMoveCommand(Address, new ContainerSlotAddress(destination, 0), 0,
            sourceRevision, destinationRevision, ContainerMoveOperation.QuickMove));
    }
    public void OnPointerEnter(PointerEventData eventData) => PointerEntered?.Invoke(this);
    public void OnPointerExit(PointerEventData eventData) => PointerExited?.Invoke(this);

    public void OnBeginDrag(PointerEventData eventData)
    {
        dragActive = false;
        if (!IsConfigured || dragLayer == null || eventData.button != PointerEventData.InputButton.Left) return;
        dragActive = true;
        DragStarted?.Invoke(this);
        canvasGroup.blocksRaycasts = false;
        ItemImage.transform.SetParent(dragLayer, true);
        ItemCountText.transform.SetParent(dragLayer, true);
        MinecraftItemGraphic.PrepareForCanvas(ItemImage, dragLayer.GetComponent<Canvas>());
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!IsConfigured || !dragActive) return;
        ItemImage.rectTransform.position = eventData.position;
        ItemCountText.rectTransform.position = eventData.position;
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (!IsConfigured || !dragActive) return;
        dragActive = false;
        canvasGroup.blocksRaycasts = true;
        InventorySlot target = eventData.pointerEnter != null
            ? eventData.pointerEnter.GetComponentInParent<InventorySlot>() : null;
        if (target != null) MoveTo(target);
        ResetVisuals();
    }

    public SessionActionResult MoveTo(InventorySlot target)
    {
        if (!IsConfigured || target == null || !target.IsConfigured || target == this ||
            !ReferenceEquals(actions, target.actions) || !ReferenceEquals(containers, target.containers))
            return SessionActionResult.Rejected(SessionRejectionReason.InvalidState);
        uint sourceRevision = containers.TryGet(Address.Container, out ItemContainerModel sourceContainer)
            ? sourceContainer.Revision : uint.MaxValue;
        uint destinationRevision = containers.TryGet(target.Address.Container, out ItemContainerModel destinationContainer)
            ? destinationContainer.Revision : uint.MaxValue;
        return actions.MoveItem(new ContainerMoveCommand(Address, target.Address, 0,
            sourceRevision, destinationRevision));
    }

    private bool TryRevision(ContainerAddress address, out uint revision)
    {
        if (containers.TryGet(address, out ItemContainerModel value)) { revision = value.Revision; return true; }
        revision = uint.MaxValue; return false;
    }

    private ContainerAddress FindQuickMoveDestination()
    {
        if (Address.Container.Kind != ContainerKind.PlayerInventory) return ContainerAddress.PlayerInventory;
        foreach (ItemContainerModel candidate in containers.All)
            if (!candidate.Address.Equals(Address.Container) && candidate.Address.Kind != ContainerKind.PlayerEquipment)
                return candidate.Address;
        return Address.Container;
    }

    private void ResetVisuals()
    {
        ItemImage.transform.SetParent(originalImageParent, true);
        ItemCountText.transform.SetParent(originalTextParent, true);
        ItemImage.rectTransform.localPosition = originalImagePosition;
        ItemCountText.rectTransform.localPosition = originalTextPosition;
        MinecraftItemGraphic.PrepareForCanvas(ItemImage, ItemImage.GetComponentInParent<Canvas>());
    }
}

#endif
