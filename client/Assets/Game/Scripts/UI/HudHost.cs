using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public static class HudZoneRegistry
{
    private static readonly HashSet<string> Supported = new HashSet<string>(StringComparer.Ordinal)
    {
        "bottom_left_feed", "top_right_actions", "hotbar_left", "hotbar_right",
        "hotbar_status", "top_center_events", "center_notifications",
    };

    public static bool Supports(string zone) => zone != null && Supported.Contains(zone);
}

/// <summary>Single owner for local and server-declared gameplay HUD elements.</summary>
public sealed class HudHost : MonoBehaviour
{
    private const float StandardActionWidth = 250f;
    public static readonly Vector2 StandardActionButtonSize = new Vector2(StandardActionWidth, 87f);

    private readonly Dictionary<string, RectTransform> zones = new Dictionary<string, RectTransform>(StringComparer.Ordinal);
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
    private readonly Dictionary<string, GameObject> serverElements =
        new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private readonly Dictionary<string, ServerUiEntryPoint> renderedServerEntries =
        new Dictionary<string, ServerUiEntryPoint>(StringComparer.Ordinal);
    private readonly Dictionary<string, ServerPrimitiveView> serverWidgets =
        new Dictionary<string, ServerPrimitiveView>(StringComparer.Ordinal);
    private readonly Dictionary<string, ServerUiHudWidget> renderedServerWidgets =
        new Dictionary<string, ServerUiHudWidget>(StringComparer.Ordinal);
    private IServerUiSession serverUi;
    private Func<string, bool> navigate;
    private readonly ClientGameUiBindingScope lifetimeBindings = new ClientGameUiBindingScope();
    private ClientGameUiBindingScope serverBindings;
#endif
    private RectTransform canvasRoot;
    private IClientGameUiLayer hudLayer;
    private RectTransform hotbarAnchor;
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
    private RectTransform coinBadge;
    private TMP_Text coinBalance;
#endif

    public RectTransform CanvasRoot => canvasRoot;
    public RectTransform EventZone => zones.TryGetValue("top_center_events", out RectTransform zone) ? zone : null;

    public void Initialize(Transform owner)
    {
        if (canvasRoot != null) return;
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(owner);
        hudLayer = ui.CreateLayerHandle("RuntimeHudUI", 100);
        canvasRoot = ((IUguiClientGameUiContainer)hudLayer.Root).RectTransform;
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        lifetimeBindings.Bind(() => MinecraftButtonFactory.PlatformModeChanged += RefreshServerElements,
            () => MinecraftButtonFactory.PlatformModeChanged -= RefreshServerElements);
#endif
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        canvasRoot.gameObject.AddComponent<InfoPanel>().Initialize(canvasRoot);
#endif
        CreateScreenZone("bottom_left_feed", new Vector2(0f, 0f), new Vector2(28f, 28f), HudGrowthDirection.Up, 0f);
        CreateScreenZone("top_right_actions", new Vector2(1f, 1f), new Vector2(-28f, -28f), HudGrowthDirection.Down, 1f);
        CreateScreenZone("top_center_events", new Vector2(.5f, 1f), new Vector2(0f, -28f), HudGrowthDirection.Down, .5f);
        CreateScreenZone("center_notifications", new Vector2(.5f, .5f), Vector2.zero, HudGrowthDirection.Down, .5f);
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        CreateCoinBadge();
#endif
    }

    public void RegisterHotbarAnchor(RectTransform anchor)
    {
        if (anchor == null) throw new ArgumentNullException(nameof(anchor));
        hotbarAnchor = anchor;
        CreateRelativeZone("hotbar_left", new Vector2(0f, .5f), new Vector2(-16f, 0f), HudGrowthDirection.Left, .5f);
        CreateRelativeZone("hotbar_right", new Vector2(1f, .5f), new Vector2(40f, -8f), HudGrowthDirection.Right, .5f);
        CreateRelativeZone("hotbar_status", new Vector2(.5f, 1f), new Vector2(0f, 16f), HudGrowthDirection.Up, .5f);
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        RefreshServerElements();
#endif
    }

    public Button AddLocalButton(string zone, string id, string text, Sprite icon, UnityAction action,
        int order, int priority, Vector2? size = null, string hotkey = null)
    {
        if (!zones.TryGetValue(zone, out RectTransform parent))
            throw new InvalidOperationException("Unknown or unavailable HUD zone: " + zone);
        Button button = MinecraftButtonFactory.Create(parent, id, action, text, icon, size ?? StandardActionButtonSize);
        MinecraftButtonFactory.SetHotkeyLabel(button, hotkey, false);
        button.gameObject.AddComponent<HudElementLayout>().Configure(id, order, priority);
        parent.GetComponent<HudLaneLayout>().MarkDirty();
        return button;
    }

    /// <summary>Local game primitives share the HUD canvas and server primitive anchor rules.</summary>
    public RectTransform AddLocalPanel(Transform parent, string id, float x, float y,
        float width, float height, string anchor, string pivot, Color color)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        var panel = ClientGameUiElementFactory.Create(parent, id, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)panel.transform;
        HudRectPlacement.Place(rect, x, y, width, height, anchor, pivot);
        Image surface = panel.GetComponent<Image>();
        surface.color = color;
        surface.raycastTarget = false;
        return rect;
    }

    public TMP_Text AddLocalText(Transform parent, string id, float x, float y,
        float width, float height, string anchor, string pivot, float fontSize,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        var value = ClientGameUiElementFactory.Create(parent, id, typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)value.transform;
        HudRectPlacement.Place(rect, x, y, width, height, anchor, pivot);
        TMP_Text label = value.GetComponent<TMP_Text>();
        MinecraftTypography.ApplyBody(label);
        label.fontSize = fontSize;
        label.color = Color.white;
        label.raycastTarget = false;
        label.alignment = alignment;
        return label;
    }

    public Button AddLocalScreenButton(Transform parent, string id, UnityAction action,
        string text, float x, float y, float width, float height,
        string anchor, string pivot, string hotkey = null)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        Button button = MinecraftButtonFactory.Create(parent, id, action, text, null,
            new Vector2(width, height));
        HudRectPlacement.Place((RectTransform)button.transform, x, y, width, height, anchor, pivot);
        MinecraftButtonFactory.SetHotkeyLabel(button, hotkey, false);
        return button;
    }

    public void SetLocalElementVisible(Component element, bool visible)
    {
        if (element == null || element.gameObject.activeSelf == visible) return;
        element.gameObject.SetActive(visible);
        element.transform.parent?.GetComponent<HudLaneLayout>()?.MarkDirty();
    }

#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
    public void BindServerUi(IServerUiSession source, Func<string, bool> navigateToWindow)
    {
        serverBindings?.Dispose();
        serverBindings = new ClientGameUiBindingScope();
        serverUi = source;
        navigate = navigateToWindow;
        if (serverUi != null)
        {
            IServerUiSession boundServer = serverUi;
            serverBindings.Bind(() => boundServer.ServerUiChanged += RefreshServerElements,
                () => boundServer.ServerUiChanged -= RefreshServerElements);
        }
        serverBindings.Bind(() => GameLocalization.Changed += RefreshLocalizedServerElements,
            () => GameLocalization.Changed -= RefreshLocalizedServerElements);
        RefreshServerElements();
    }

    private void RefreshServerElements() => ReconcileServerElements(false);

    private void RefreshLocalizedServerElements() => ReconcileServerElements(true);

    private void ReconcileServerElements(bool force)
    {
        RefreshCoinBalance();
        ReconcileServerWidgets();
        var next = new Dictionary<string, ServerUiEntryPoint>(StringComparer.Ordinal);
        if (serverUi != null && navigate != null)
            foreach (ServerUiEntryPoint entry in serverUi.ServerUiEntryPoints)
                if (entry.Template == "hud_button" && entry.Behavior == "navigate" &&
                    HudZoneRegistry.Supports(entry.Zone) && zones.ContainsKey(entry.Zone) &&
                    MinecraftButtonFactory.MatchesPlatform(entry.PlatformOnly)) next[entry.Id] = entry;
        var removed = new List<string>();
        foreach (var pair in serverElements)
            if (force || !next.TryGetValue(pair.Key, out ServerUiEntryPoint entry) ||
                !ReferenceEquals(renderedServerEntries[pair.Key], entry)) removed.Add(pair.Key);
        foreach (string id in removed)
        {
            GameObject old = serverElements[id];
            if (old != null)
            {
                HudLaneLayout lane = old.transform.parent?.GetComponent<HudLaneLayout>();
                old.SetActive(false);
                if (lane != null) lane.MarkDirty();
                Destroy(old);
            }
            serverElements.Remove(id);
            renderedServerEntries.Remove(id);
        }
        foreach (ServerUiEntryPoint entryPoint in next.Values)
        {
            if (serverElements.ContainsKey(entryPoint.Id)) continue;
            ServerUiEntryPoint captured = entryPoint;
            ServerUiChromeStyle style = captured.Style;
            Button button = style == null
                ? AddLocalButton(captured.Zone, "ServerHud_" + captured.Id, captured.Text,
                    MinecraftGuiTheme.GetServerUiSprite(captured.Icon),
                    () => navigate(captured.TargetWindowId), captured.Order, captured.Priority)
                : MinecraftButtonFactory.Create(canvasRoot, "ServerHud_" + captured.Id,
                    () => navigate(captured.TargetWindowId), style.Text ?? captured.Text,
                    MinecraftGuiTheme.GetServerUiSprite(captured.Icon),
                    new Vector2(style.Width, style.Height));
            if (style != null)
            {
                ServerPrimitiveView.Place((RectTransform)button.transform, style.X, style.Y,
                    style.Width, style.Height, style.Anchor, style.Pivot);
                Image background = button.GetComponent<Image>();
                if (background != null)
                {
                    if (!string.IsNullOrEmpty(style.Asset))
                        MinecraftGuiTheme.ApplyServerUiImage(background, style.Asset);
                    if (!string.IsNullOrEmpty(style.BackgroundColor) &&
                        ColorUtility.TryParseHtmlString(style.BackgroundColor, out Color backgroundColor))
                        background.color = backgroundColor;
                }
                TMP_Text label = button.GetComponentInChildren<TMP_Text>();
                if (label != null)
                {
                    label.fontSize = style.FontSize;
                    label.enableAutoSizing = style.AutoSize;
                    if (label.enableAutoSizing)
                    {
                        label.fontSizeMin = style.MinFontSize >= 12f ? style.MinFontSize : 12f;
                        label.fontSizeMax = style.FontSize;
                    }
                    if (style.FontStyle == "bold") MinecraftTypography.ApplyStrong(label);
                    else MinecraftTypography.ApplyBody(label);
                    label.margin = Vector4.one * style.Padding;
                    label.fontStyle = style.FontStyle == "bold" ? FontStyles.Bold :
                        style.FontStyle == "italic" ? FontStyles.Italic : FontStyles.Normal;
                    if (style.VerticalAlign == "top") label.verticalAlignment = VerticalAlignmentOptions.Top;
                    else if (style.VerticalAlign == "bottom") label.verticalAlignment = VerticalAlignmentOptions.Bottom;
                    else label.verticalAlignment = VerticalAlignmentOptions.Middle;
                    label.alignment = style.Align == "left" ? TextAlignmentOptions.MidlineLeft :
                        style.Align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center;
                    if (!string.IsNullOrEmpty(style.Color) &&
                        ColorUtility.TryParseHtmlString(style.Color, out Color textColor))
                        label.color = textColor;
                }
            }
            MinecraftButtonFactory.SetHotkeyLabel(button, captured.HotkeyHint);
            if (style?.Hidden == true) button.gameObject.SetActive(false);
            serverElements.Add(captured.Id, button.gameObject);
            renderedServerEntries.Add(captured.Id, captured);
        }
    }

    private void ReconcileServerWidgets()
    {
        var next = new Dictionary<string, ServerUiHudWidget>(StringComparer.Ordinal);
        if (serverUi != null)
            foreach (ServerUiHudWidget widget in serverUi.ServerUiHudWidgets)
                if ((widget.Zone == "screen" || zones.ContainsKey(widget.Zone)) &&
                    MinecraftButtonFactory.MatchesPlatform(widget.PlatformOnly)) next[widget.Id] = widget;
        var removed = new List<string>();
        bool screenOrderDirty = false;
        foreach (var pair in serverWidgets)
            if (!next.ContainsKey(pair.Key)) removed.Add(pair.Key);
        foreach (string id in removed)
        {
            if (renderedServerWidgets.TryGetValue(id, out ServerUiHudWidget previous) &&
                previous.Zone == "screen") screenOrderDirty = true;
            ServerPrimitiveView view = serverWidgets[id];
            if (view != null)
            {
                HudLaneLayout lane = view.WindowRect?.parent?.GetComponent<HudLaneLayout>();
                view.Close();
                if (lane != null) lane.MarkDirty();
                if (view.WindowRect != null) Destroy(view.WindowRect.gameObject);
                Destroy(view.gameObject);
            }
            serverWidgets.Remove(id);
            renderedServerWidgets.Remove(id);
        }
        foreach (ServerUiHudWidget widget in next.Values)
        {
            Transform parent = widget.Zone == "screen" ? canvasRoot : zones[widget.Zone];
            bool changed = !renderedServerWidgets.TryGetValue(widget.Id, out ServerUiHudWidget previous) ||
                !ReferenceEquals(previous, widget);
            if (!changed) continue;
            if (widget.Zone == "screen" || previous?.Zone == "screen") screenOrderDirty = true;
            if (!serverWidgets.TryGetValue(widget.Id, out ServerPrimitiveView view) || view == null)
            {
                var host = ClientGameUiElementFactory.Create(parent, "ServerHudElement_" + widget.Id, typeof(ServerPrimitiveView));
                host.transform.SetParent(transform, false);
                view = host.GetComponent<ServerPrimitiveView>();
                view.InitializeHud(parent, serverUi, serverUi as IInventorySession, widget.Canvas, navigate);
                serverWidgets[widget.Id] = view;
            }
            else
            {
                HudLaneLayout previousLane = view.WindowRect.parent?.GetComponent<HudLaneLayout>();
                if (view.WindowRect.parent != parent) view.WindowRect.SetParent(parent, false);
                if (previousLane != null) previousLane.MarkDirty();
                view.Apply(widget.Canvas);
            }
            RectTransform rect = view.WindowRect;
            if (widget.Zone == "screen")
            {
                ServerPrimitiveView.Place(rect, widget.X, widget.Y, widget.Canvas.CanvasWidth,
                    widget.Canvas.CanvasHeight, widget.Anchor, widget.Pivot);
            }
            else
            {
                HudElementLayout layout = rect.GetComponent<HudElementLayout>();
                if (layout == null) layout = rect.gameObject.AddComponent<HudElementLayout>();
                layout.Configure(widget.Id, widget.Order, widget.Priority);
                parent.GetComponent<HudLaneLayout>().MarkDirty();
            }
            renderedServerWidgets[widget.Id] = widget;
        }
        if (!screenOrderDirty) return;
        var screenWidgets = new List<ServerUiHudWidget>();
        foreach (ServerUiHudWidget widget in next.Values)
            if (widget.Zone == "screen") screenWidgets.Add(widget);
        screenWidgets.Sort((a, b) =>
        {
            int order = a.Order.CompareTo(b.Order);
            if (order != 0) return order;
            int priority = a.Priority.CompareTo(b.Priority);
            return priority != 0 ? priority : string.CompareOrdinal(a.Id, b.Id);
        });
        foreach (ServerUiHudWidget widget in screenWidgets)
            serverWidgets[widget.Id].WindowRect.SetAsLastSibling();
    }

    private void CreateCoinBadge()
    {
        RectTransform actions = zones["top_right_actions"];
        var badgeObject = ClientGameUiElementFactory.Create(actions, "CoinBalance", typeof(CanvasRenderer),
            typeof(Image), typeof(HudElementLayout));
        coinBadge = (RectTransform)badgeObject.transform;
        coinBadge.anchorMin = coinBadge.anchorMax = coinBadge.pivot = Vector2.one;
        coinBadge.anchoredPosition = Vector2.zero;
        coinBadge.sizeDelta = new Vector2(StandardActionWidth, 58f);
        badgeObject.GetComponent<HudElementLayout>().Configure("coin_balance", -100, 1000);
        Image image = badgeObject.GetComponent<Image>();
        MinecraftGuiTheme.ApplyPressedButtonSurface(image);
        image.raycastTarget = false;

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

        var textObject = ClientGameUiElementFactory.Create(coinBadge, "Amount", typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(58f, 6f);
        textRect.offsetMax = new Vector2(-10f, -6f);
        coinBalance = textObject.GetComponent<TMP_Text>();
        coinBalance.alignment = TextAlignmentOptions.MidlineLeft;
        coinBalance.color = Color.white;
        coinBalance.fontSize = 40f;
        coinBalance.enableAutoSizing = true;
        coinBalance.fontSizeMin = 16f;
        coinBalance.fontSizeMax = 40f;
        coinBalance.textWrappingMode = TextWrappingModes.NoWrap;
        coinBalance.overflowMode = TextOverflowModes.Ellipsis;
        coinBalance.raycastTarget = false;
        MinecraftTypography.ApplyStrong(coinBalance);
        coinBadge.gameObject.SetActive(false);
        actions.GetComponent<HudLaneLayout>().MarkDirty();
    }

    private void RefreshCoinBalance()
    {
        if (coinBadge == null) return;
        coinBadge.gameObject.SetActive(serverUi != null && serverUi.ServerUiWindows.Count > 0);
        if (coinBadge.gameObject.activeSelf)
            coinBalance.text = serverUi.Coins.ToString();
        coinBadge.parent.GetComponent<HudLaneLayout>().MarkDirty();
    }
#endif

    private void CreateScreenZone(string id, Vector2 anchor, Vector2 position, HudGrowthDirection direction,
        float crossAlignment)
    {
        RectTransform zone = CreateZone(canvasRoot, id, anchor, position, direction, crossAlignment);
        zones.Add(id, zone);
    }

    private void CreateRelativeZone(string id, Vector2 anchor, Vector2 position, HudGrowthDirection direction,
        float crossAlignment)
    {
        if (zones.ContainsKey(id)) return;
        RectTransform zone = CreateZone(hotbarAnchor, id, anchor, position, direction, crossAlignment);
        zones.Add(id, zone);
    }

    private static RectTransform CreateZone(Transform parent, string id, Vector2 anchor, Vector2 position,
        HudGrowthDirection direction, float crossAlignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, id, typeof(HudLaneLayout));
        RectTransform rect = (RectTransform)value.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = Vector2.zero;
        value.GetComponent<HudLaneLayout>().Configure(direction, 12f, crossAlignment);
        return rect;
    }

    private void OnDestroy()
    {
        hudLayer?.Dispose();
        hudLayer = null;
        canvasRoot = null;
#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
        serverBindings?.Dispose();
        lifetimeBindings.Dispose();
#endif
    }
}
