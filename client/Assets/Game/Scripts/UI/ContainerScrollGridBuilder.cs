#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed class ContainerScrollGridView : MonoBehaviour
{
    public ScrollRect ScrollRect { get; private set; }
    public Scrollbar Scrollbar { get; private set; }
    public IReadOnlyList<ContainerSlotView> Slots { get; private set; }

    public static ContainerScrollGridView Create(Transform parent, ContainerAddress container, int firstSlot,
        int slotCount, int columns, int visibleRows, ContainerCollection containers, IInventoryActions actions,
        ContainerSlotStyle? style = null, Vector2? spacing = null)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        if (visibleRows <= 0) throw new ArgumentOutOfRangeException(nameof(visibleRows));
        ContainerSlotStyle appearance = style ?? ContainerSlotStyle.Minecraft;
        Vector2 gap = spacing ?? new Vector2(4f, 4f);
        float viewportWidth = columns * appearance.Size.x + (columns - 1) * gap.x;
        float viewportHeight = visibleRows * appearance.Size.y + (visibleRows - 1) * gap.y;
        const float scrollbarGap = 16f;
        const float scrollbarWidth = 40f;
        bool needsScrollbar = slotCount > columns * visibleRows;

        var rootObject = ClientGameUiElementFactory.Create(parent, "ScrollableContainer", typeof(ContainerScrollGridView));
        RectTransform root = (RectTransform)rootObject.transform;
        root.sizeDelta = new Vector2(viewportWidth + (needsScrollbar ? scrollbarGap + scrollbarWidth : 0f), viewportHeight);

        var viewportObject = ClientGameUiElementFactory.Create(root, "Viewport", typeof(RectMask2D), typeof(ScrollRect));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0f, 1f);
        viewport.sizeDelta = new Vector2(viewportWidth, viewportHeight);

        var contentObject = ClientGameUiElementFactory.Create(viewport, "Content", typeof(ContentSizeFitter));
        RectTransform content = (RectTransform)contentObject.transform;
        content.anchorMin = content.anchorMax = content.pivot = new Vector2(0f, 1f);
        content.sizeDelta = new Vector2(viewportWidth, 0f);
        ContentSizeFitter fitter = contentObject.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        IReadOnlyList<ContainerSlotView> slots = ContainerGridBuilder.CreateGrid(content, container, firstSlot,
            slotCount, columns, containers, actions, appearance, gap);

        Scrollbar scrollbar = needsScrollbar ? CreateScrollbar(root, viewportWidth + scrollbarGap, scrollbarWidth) : null;
        ScrollRect scrollRect = viewportObject.GetComponent<ScrollRect>();
        scrollRect.content = content;
        scrollRect.viewport = viewport;
        scrollRect.horizontal = false;
        scrollRect.vertical = needsScrollbar;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.inertia = true;
        scrollRect.scrollSensitivity = appearance.Size.y * 0.5f;
        scrollRect.verticalScrollbar = scrollbar;
        scrollRect.verticalScrollbarVisibility = needsScrollbar
            ? ScrollRect.ScrollbarVisibility.Permanent
            : ScrollRect.ScrollbarVisibility.AutoHide;
        scrollRect.verticalNormalizedPosition = 1f;

        ContainerScrollGridView view = rootObject.GetComponent<ContainerScrollGridView>();
        view.ScrollRect = scrollRect;
        view.Scrollbar = scrollbar;
        view.Slots = slots;
        return view;
    }

    private static Scrollbar CreateScrollbar(RectTransform parent, float x, float width)
    {
        var trackObject = ClientGameUiElementFactory.Create(parent, "Scrollbar", typeof(CanvasRenderer), typeof(Image),
            typeof(Scrollbar));
        RectTransform track = (RectTransform)trackObject.transform;
        track.anchorMin = track.anchorMax = track.pivot = new Vector2(0f, 1f);
        track.anchoredPosition = new Vector2(x, 0f);
        track.sizeDelta = new Vector2(width, parent.sizeDelta.y);
        MinecraftGuiTheme.ApplySlot(trackObject.GetComponent<Image>());

        var areaObject = ClientGameUiElementFactory.Create(track, "Sliding Area");
        RectTransform area = (RectTransform)areaObject.transform;
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(5f, 5f);
        area.offsetMax = new Vector2(-5f, -5f);

        var handleObject = ClientGameUiElementFactory.Create(area, "Handle", typeof(CanvasRenderer), typeof(Image));
        RectTransform handle = (RectTransform)handleObject.transform;
        handle.anchorMin = Vector2.zero;
        handle.anchorMax = Vector2.one;
        handle.offsetMin = handle.offsetMax = Vector2.zero;
        Image handleImage = handleObject.GetComponent<Image>();
        MinecraftGuiTheme.ApplyButtonSurface(handleImage);

        Scrollbar scrollbar = trackObject.GetComponent<Scrollbar>();
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImage;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
        return scrollbar;
    }
}

#endif
