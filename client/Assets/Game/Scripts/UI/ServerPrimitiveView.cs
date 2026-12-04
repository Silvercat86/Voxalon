#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Renders bounded server primitives without interpreting domain-specific window IDs.</summary>
public sealed class ServerPrimitiveView : MonoBehaviour, IServerUiView
{
    private IServerUiSession session;
    private IInventorySession inventory;
    private ServerUiWindow window;
    private RectTransform root;
    private Func<string, bool> navigate;
    private readonly Dictionary<string, TMP_InputField> inputs = new Dictionary<string, TMP_InputField>(StringComparer.Ordinal);
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private readonly Dictionary<string, Transform> rendered = new Dictionary<string, Transform>(StringComparer.Ordinal);
    private readonly Dictionary<string, UnityEngine.UI.ScrollRect> scrolls =
        new Dictionary<string, UnityEngine.UI.ScrollRect>(StringComparer.Ordinal);
    private readonly List<(ServerUiPrimitive primitive, RectTransform rect, TMP_Text label)> dynamicElements =
        new List<(ServerUiPrimitive, RectTransform, TMP_Text)>();
    private readonly List<(ServerUiPrimitive primitive, Transform content)> listRules =
        new List<(ServerUiPrimitive, Transform)>();
    private Transform player;
    private string pendingInputAction;
    private string pendingInputText;
    private float pendingInputAt;
    private bool forceRebuild;
    private bool hudMode;

    public string WindowId => window?.Id ?? string.Empty;
    public bool IsOpen => root != null && root.gameObject.activeSelf;
    public RectTransform WindowRect => root;

    public void SetNavigation(Func<string, bool> callback) => navigate = callback;

    public void Initialize(Transform parent, IServerUiSession actions, IInventorySession inventory,
        ServerUiWindow initialWindow)
    {
        if (root != null) return;
        session = actions ?? throw new ArgumentNullException(nameof(actions));
        this.inventory = inventory;
        player = UnityEngine.Object.FindAnyObjectByType<Player>()?.transform;
        window = initialWindow ?? throw new ArgumentNullException(nameof(initialWindow));
        var frame = ClientGameUiElementFactory.Create(parent, "ServerUi_" + window.Id, typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image));
        root = (RectTransform)frame.transform;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = new Vector2(window.CanvasWidth, window.CanvasHeight);
        MinecraftGuiTheme.ApplyWindow(frame.GetComponent<UnityEngine.UI.Image>());
        bindings.Bind(() => GameLocalization.Changed += Refresh,
            () => GameLocalization.Changed -= Refresh);
        bindings.Bind(() => MinecraftButtonFactory.PlatformModeChanged += RefreshPlatformVisibility,
            () => MinecraftButtonFactory.PlatformModeChanged -= RefreshPlatformVisibility);
        Apply(window);
        frame.SetActive(false);
    }

    public void InitializeHud(Transform parent, IServerUiSession actions, IInventorySession inventory,
        ServerUiWindow canvas, Func<string, bool> navigateToWindow)
    {
        hudMode = true;
        Initialize(parent, actions, inventory, canvas);
        SetNavigation(navigateToWindow);
        root.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
        Open();
    }

    public void Apply(ServerUiWindow next)
    {
        if (root == null || next == null || next.Id != window.Id) return;
        Vector2 canvasSize = new Vector2(next.CanvasWidth, next.CanvasHeight);
        if (root.sizeDelta != canvasSize) root.sizeDelta = canvasSize;
        UnityEngine.UI.Image frameImage = root.GetComponent<UnityEngine.UI.Image>();
        if (hudMode) frameImage.raycastTarget = false;
        if (rendered.Count == 0 || next.FrameAsset != window.FrameAsset)
        {
            if (!string.IsNullOrEmpty(next.FrameAsset))
                MinecraftGuiTheme.ApplyServerUiImage(frameImage, next.FrameAsset);
            else MinecraftGuiTheme.ApplyWindow(frameImage);
        }
        if (rendered.Count == 0 || next.FrameColor != window.FrameColor)
            frameImage.color = ResolveColor(next.FrameColor, Color.white);
        if (!forceRebuild && CanPatch(next))
        {
            Patch(next);
            return;
        }
        if (!forceRebuild && TryReconcileLeaves(next)) return;
        var remembered = new Dictionary<string, string>(StringComparer.Ordinal);
        var scrollPositions = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var pair in scrolls)
            if (pair.Value != null) scrollPositions[pair.Key] = pair.Value.verticalNormalizedPosition;
        string focusedInput = null;
        int caret = 0;
        foreach (KeyValuePair<string, TMP_InputField> pair in inputs)
            if (pair.Value != null)
            {
                remembered[pair.Key] = pair.Value.text;
                if (pair.Value.isFocused)
                {
                    focusedInput = pair.Key;
                    caret = pair.Value.caretPosition;
                }
            }
        inputs.Clear();
        rendered.Clear();
        scrolls.Clear();
        dynamicElements.Clear();
        listRules.Clear();
        foreach (Transform child in root)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        window = next;
        if (window.ModalPrimitives.Count > 0) pendingInputAction = null;
        ServerUiChromeStyle title = window.TitleStyle;
        if (title != null && (title.BackgroundColor != null || title.Asset != null))
        {
            var titleBackground = ClientGameUiElementFactory.Create(root, "TitleBackground",
                typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            Place((RectTransform)titleBackground.transform, title.X, title.Y,
                title.Width, title.Height, title.Anchor, title.Pivot);
            UnityEngine.UI.Image titleImage = titleBackground.GetComponent<UnityEngine.UI.Image>();
            if (title.Asset != null) MinecraftGuiTheme.ApplyServerUiImage(titleImage, title.Asset);
            titleImage.color = ResolveColor(title.BackgroundColor, Color.white);
            titleImage.raycastTarget = false;
            titleBackground.SetActive(!title.Hidden);
        }
        TMP_Text heading = CreateText(root, "Title", title?.Text ?? window.Title,
            title?.FontSize ?? 38f, title?.Align ?? "left",
            ResolveColor(title?.Color, Color.white));
        if (title?.FontStyle == "normal" || title?.FontStyle == "italic")
            MinecraftTypography.ApplyBody(heading);
        else MinecraftTypography.ApplyStrong(heading);
        if (title?.FontStyle == "normal") heading.fontStyle = FontStyles.Normal;
        else if (title?.FontStyle == "bold") heading.fontStyle = FontStyles.Bold;
        else if (title?.FontStyle == "italic") heading.fontStyle = FontStyles.Italic;
        if (title?.VerticalAlign == "top") heading.verticalAlignment = VerticalAlignmentOptions.Top;
        else if (title?.VerticalAlign == "bottom") heading.verticalAlignment = VerticalAlignmentOptions.Bottom;
        else if (title?.VerticalAlign == "middle") heading.verticalAlignment = VerticalAlignmentOptions.Middle;
        heading.enableAutoSizing = title?.AutoSize ?? false;
        if (heading.enableAutoSizing)
        {
            heading.fontSizeMin = title.MinFontSize >= 12f ? title.MinFontSize : 12f;
            heading.fontSizeMax = title.FontSize;
        }
        Place((RectTransform)heading.transform, title?.X ?? 42f, title?.Y ?? 24f,
            title?.Width ?? window.CanvasWidth - 84f, title?.Height ?? 55f,
            title?.Anchor, title?.Pivot);
        heading.margin = Vector4.one * (title?.Padding ?? 0f);
        heading.gameObject.SetActive(title == null || !title.Hidden);
        BuildLayer(window.Primitives, remembered, scrollPositions);
        if (window.ModalPrimitives.Count > 0)
        {
            var blocker = ClientGameUiElementFactory.Create(root, "ModalBlocker", typeof(CanvasRenderer),
                typeof(UnityEngine.UI.Image));
            Place((RectTransform)blocker.transform, 0f, 0f,
                window.CanvasWidth, window.CanvasHeight);
            blocker.GetComponent<UnityEngine.UI.Image>().color = ResolveColor(window.ModalColor,
                new Color(0f, 0f, 0f, .65f));
            BuildLayer(window.ModalPrimitives, remembered, scrollPositions);
        }
        BindLists();
        RefreshPlatformVisibility();
        if (focusedInput != null && inputs.TryGetValue(focusedInput, out TMP_InputField focused) &&
            window.ModalPrimitives.Count == 0)
            StartCoroutine(RestoreFocus(focused, caret));
    }

    private void BuildLayer(IReadOnlyList<ServerUiPrimitive> primitives,
        IReadOnlyDictionary<string, string> remembered, IReadOnlyDictionary<string, float> positions)
    {
        var parents = new Dictionary<string, Transform>(StringComparer.Ordinal);
        var remaining = new List<ServerUiPrimitive>(primitives);
        while (remaining.Count > 0)
        {
            int built = 0;
            for (int index = 0; index < remaining.Count;)
            {
                ServerUiPrimitive primitive = remaining[index];
                if (!string.IsNullOrEmpty(primitive.ParentId) &&
                    !parents.TryGetValue(primitive.ParentId, out _)) { index++; continue; }
                Transform parent = string.IsNullOrEmpty(primitive.ParentId) ? root : parents[primitive.ParentId];
                Transform children = BuildPrimitive(parent, primitive, remembered, positions);
                ApplyPrimitiveStyle(children, primitive);
                if (!string.IsNullOrEmpty(primitive.Tooltip) && children is RectTransform tipRect)
                {
                    InfoPanel info = root.GetComponentInParent<Canvas>()?.GetComponent<InfoPanel>();
                    if (info != null)
                    {
                        Graphic hitArea = children.GetComponent<Graphic>();
                        if (hitArea == null)
                        {
                            hitArea = children.gameObject.AddComponent<UnityEngine.UI.Image>();
                            hitArea.color = Color.clear;
                        }
                        hitArea.raycastTarget = true;
                        bool tapToShow = tipRect.GetComponentInChildren<Selectable>(true) == null &&
                            tipRect.GetComponentInChildren<InventorySlot>(true) == null;
                        children.gameObject.AddComponent<ServerPrimitiveTooltip>().Initialize(info,
                            tipRect, primitive.Tooltip, tapToShow);
                    }
                }
                parents.Add(primitive.Id, children);
                rendered.Add(primitive.Id, children);
                if (primitive.Kind == "list" || primitive.Kind == "grid")
                    listRules.Add((primitive, children));
                remaining.RemoveAt(index);
                built++;
            }
            if (built == 0) break;
        }
    }

    private Transform BuildPrimitive(Transform parent, ServerUiPrimitive primitive,
        IReadOnlyDictionary<string, string> remembered, IReadOnlyDictionary<string, float> positions)
    {
        Transform shared = TryBuildWithSharedUi(parent, primitive, remembered, positions);
        if (shared != null) return shared;
        switch (primitive.Kind)
        {
            case "panel": return BuildPanel(parent, primitive);
            case "text": return BuildText(parent, primitive);
            case "input": return BuildInput(parent, primitive, remembered);
            case "button": return BuildButton(parent, primitive);
            case "group": case "section": case "list": case "grid": case "row": case "scroll":
                return BuildContainer(parent, primitive, positions);
            case "spacer": case "divider": case "image": case "filled_image": case "item_icon": case "item_slot":
            case "progress": case "compass": case "stat_icons": case "timer": case "distance":
            case "badge": case "tabs": case "toggle": case "slider": case "stepper":
            case "dropdown": case "notification": case "avatar":
                return BuildExtended(parent, primitive);
        }
        return parent;
    }

    /// <summary>Adapts VOXALON data and actions to the game independent Game.UI primitive API.</summary>
    private Transform TryBuildWithSharedUi(Transform parent, ServerUiPrimitive primitive,
        IReadOnlyDictionary<string, string> remembered, IReadOnlyDictionary<string, float> positions)
    {
        ClientGameUiService service = parent.GetComponentInParent<ClientGameUiService>();
        if (service == null) return null;
        // Inventory rendering remains an adapter because its payload and validation are domain specific.
        if ((primitive.Kind == "item_slot" || primitive.Kind == "item_icon") &&
            !string.IsNullOrEmpty(primitive.ContainerKind)) return null;
        var options = new ClientGameUiPrimitiveOptions
        {
            Id = primitive.Id, Kind = primitive.Kind, Text = primitive.Text, Placeholder = primitive.Text,
            Tooltip = primitive.Tooltip, Asset = primitive.Asset, Position = new Vector2(primitive.X, -primitive.Y),
            Size = new Vector2(primitive.Width, primitive.Height), FontSize = primitive.FontSize,
            Color = ResolveColor(primitive.Color, Color.white),
            Background = ResolveColor(primitive.BackgroundColor, new Color(.1f,.12f,.15f,.95f)),
            Accent = ResolveColor(primitive.Color, new Color(.35f,.65f,.9f,1f)),
            Value = primitive.Kind == "progress" || primitive.Kind == "filled_image"
                ? Mathf.InverseLerp(primitive.Min, primitive.Max, primitive.Value) : primitive.Value,
            Minimum = primitive.Min, Maximum = primitive.Max,
            Step = primitive.Step, Spacing = primitive.Spacing, Padding = primitive.Padding,
            Columns = primitive.Kind == "stat_icons" ? Mathf.CeilToInt(primitive.Max-primitive.Min) : primitive.Columns,
            MaxLength = primitive.MaxLength, SelectedIndex = primitive.SelectedIndex,
            Enabled = primitive.Enabled && !primitive.Pending, Visible = primitive.Visible,
            Horizontal = primitive.Kind == "row", Sprite = MinecraftGuiTheme.GetServerUiSprite(primitive.Asset),
            FillDirection = primitive.FillDirection, Options = primitive.Options,
            Clicked = () => Activate(FindPrimitive(primitive.Id)),
            Changed = value =>
            {
                if (primitive.Kind == "input")
                { pendingInputAction=primitive.ChangeActionId; pendingInputText=value; pendingInputAt=Time.unscaledTime+.3f; }
                else Activate(FindPrimitive(primitive.Id),value);
            },
            Submitted = value => Activate(FindPrimitive(primitive.Id),value),
            ValueChanged = value =>
            {
                string formatted=value.ToString("G9",System.Globalization.CultureInfo.InvariantCulture);
                pendingInputAction=primitive.ActionId;pendingInputText=formatted;pendingInputAt=Time.unscaledTime+.3f;
            },
            DragPayload = () => new { primitive.ItemId, primitive.Count, primitive.Components },
            Dropped = _ => { }
        };
        if (remembered.TryGetValue(primitive.Id,out string previous)) options.Text=previous;
        IClientGameUiPrimitive handle=service.CreatePrimitive(new UguiClientGameUiContainer(parent as RectTransform),options);
        RectTransform rect=handle.Root!=null?handle.Root.transform as RectTransform:null;
        if(rect==null){handle.Dispose();return null;}
        ServerPrimitiveView.Place(rect,primitive.X,primitive.Y,primitive.Width,primitive.Height,primitive.Anchor,primitive.Pivot);
        if(primitive.Kind=="item_icon"||primitive.Kind=="item_slot")
        {
            if(primitive.Kind=="item_slot")MinecraftGuiTheme.ApplySlot(rect.GetComponent<Image>());
            var iconObject=ClientGameUiElementFactory.Create(rect,"ItemVisual",typeof(CanvasRenderer),typeof(RawImage));
            RectTransform iconRect=(RectTransform)iconObject.transform;
            iconRect.anchorMin=Vector2.zero;iconRect.anchorMax=Vector2.one;iconRect.offsetMin=iconRect.offsetMax=Vector2.zero;
            RawImage icon=iconObject.GetComponent<RawImage>();icon.raycastTarget=false;
            MinecraftItemGraphic.Apply(icon,(Items)primitive.ItemId,primitive.Components,Color.white);
            if(primitive.Count>1)
            {
                TMP_Text count=CreateText(rect,"Count",primitive.Count.ToString(),Mathf.Max(12f,primitive.FontSize),"right",Color.white);
                Place((RectTransform)count.transform,2f,2f,primitive.Width-4f,primitive.Height-4f);
                count.alignment=TextAlignmentOptions.BottomRight;
            }
        }
        if(primitive.Kind=="input")
        {
            TMP_InputField input=rect.GetComponent<TMP_InputField>();
            if(input!=null){input.interactable=primitive.Enabled&&!primitive.Pending;inputs[primitive.Id]=input;}
        }
        Transform result=rect;
        if(primitive.Kind=="scroll")
        {
            ScrollRect scroll=rect.GetComponent<ScrollRect>();if(scroll!=null){scrolls[primitive.Id]=scroll;if(positions.TryGetValue(primitive.Id,out float pos))StartCoroutine(RestoreScroll(scroll,pos));if(handle.Container is IUguiClientGameUiContainer content)result=content.RectTransform;}
        }
        if(primitive.Kind=="list"||primitive.Kind=="grid")listRules.Add((primitive,result));
        if(primitive.Kind=="timer"||primitive.Kind=="distance"||primitive.Kind=="compass")
            dynamicElements.Add((primitive,rect,rect.GetComponentInChildren<TMP_Text>()));
        if(!string.IsNullOrEmpty(primitive.Tooltip))
        {
            InfoPanel info=root.GetComponentInParent<Canvas>()?.GetComponent<InfoPanel>();
            if(info!=null){Graphic g=rect.GetComponent<Graphic>();if(g!=null)g.raycastTarget=true;rect.gameObject.AddComponent<ServerPrimitiveTooltip>().Initialize(info,rect,primitive.Tooltip,true);}
        }
        return result;
    }

    public void Open() { if (root != null) root.gameObject.SetActive(true); }
    public void Close()
    {
        pendingInputAction = null;
        if (root != null) root.gameObject.SetActive(false);
    }

    private Transform BuildPanel(Transform parent, ServerUiPrimitive primitive)
    {
        var panel = ClientGameUiElementFactory.Create(parent, primitive.Id, typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image));
        Place((RectTransform)panel.transform, primitive.X, primitive.Y, primitive.Width, primitive.Height);
        UnityEngine.UI.Image image = panel.GetComponent<UnityEngine.UI.Image>();
        image.color = ResolveColor(primitive.Color, new Color(.12f, .14f, .18f, .9f));
        image.raycastTarget = false;
        panel.SetActive(primitive.Visible);
        return panel.transform;
    }

    private Transform BuildText(Transform parent, ServerUiPrimitive primitive)
    {
        TMP_Text label = CreateText(parent, primitive.Id, primitive.Text, primitive.FontSize,
            primitive.Align, ResolveColor(primitive.Color, Color.white));
        Place((RectTransform)label.transform, primitive.X, primitive.Y, primitive.Width, primitive.Height);
        label.gameObject.SetActive(primitive.Visible);
        return label.transform;
    }

    private Transform BuildInput(Transform parent, ServerUiPrimitive primitive, IReadOnlyDictionary<string, string> remembered)
    {
        var field = ClientGameUiElementFactory.Create(parent, primitive.Id, typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image), typeof(TMP_InputField));
        RectTransform rect = (RectTransform)field.transform;
        Place(rect, primitive.X, primitive.Y, primitive.Width, primitive.Height);
        UnityEngine.UI.Image surface = field.GetComponent<UnityEngine.UI.Image>();
        surface.color = !string.IsNullOrEmpty(primitive.Error)
            ? new Color(.35f, .08f, .08f, 1f)
            : ResolveColor(primitive.Color, new Color(.08f, .09f, .11f, 1f));
        TMP_Text value = CreateText(rect, "Value", string.Empty, primitive.FontSize, primitive.Align, Color.white);
        float inset = primitive.Padding > 0f ? primitive.Padding : 12f;
        float textHeight = primitive.Height - (string.IsNullOrEmpty(primitive.Error) ? 12f : 32f);
        Place((RectTransform)value.transform, inset, 6f,
            Mathf.Max(1f, primitive.Width - inset * 2f), textHeight);
        TMP_Text placeholder = CreateText(rect, "Placeholder", primitive.Text, primitive.FontSize,
            primitive.Align, new Color(.7f, .72f, .75f, 1f));
        Place((RectTransform)placeholder.transform, inset, 6f,
            Mathf.Max(1f, primitive.Width - inset * 2f), textHeight);
        if (!string.IsNullOrEmpty(primitive.Error))
        {
            TMP_Text error = CreateText(rect, "Error", primitive.Error, 16f, "left",
                new Color(1f, .6f, .6f, 1f));
            Place((RectTransform)error.transform, inset, primitive.Height - 24f,
                Mathf.Max(1f, primitive.Width - inset * 2f), 20f);
        }
        TMP_InputField input = field.GetComponent<TMP_InputField>();
        input.textViewport = rect;
        input.textComponent = (TextMeshProUGUI)value;
        input.placeholder = (TextMeshProUGUI)placeholder;
        input.characterLimit = primitive.MaxLength;
        input.lineType = TMP_InputField.LineType.SingleLine;
        if (primitive.InputType == "number") input.contentType = TMP_InputField.ContentType.DecimalNumber;
        input.interactable = !primitive.Pending;
        if (remembered.TryGetValue(primitive.Id, out string previous)) input.SetTextWithoutNotify(previous);
        if (!string.IsNullOrEmpty(primitive.ChangeActionId))
            input.onValueChanged.AddListener(value =>
            {
                pendingInputAction = primitive.ChangeActionId;
                pendingInputText = value;
                pendingInputAt = Time.unscaledTime + .3f;
            });
        inputs.Add(primitive.Id, input);
        field.SetActive(primitive.Visible);
        return field.transform;
    }

    private Transform BuildButton(Transform parent, ServerUiPrimitive primitive)
    {
        UnityEngine.UI.Button button = MinecraftButtonFactory.Create(parent, primitive.Id,
            () => Activate(FindPrimitive(primitive.Id)), primitive.Text, null,
            new Vector2(primitive.Width, primitive.Height));
        Place((RectTransform)button.transform, primitive.X, primitive.Y, primitive.Width, primitive.Height);
        button.interactable = primitive.Enabled && !primitive.Pending;
        TMP_Text label = button.transform.Find("Text")?.GetComponent<TMP_Text>();
        if (label != null)
        {
            label.fontSize = primitive.FontSize;
            label.enableAutoSizing = false;
            label.color = ResolveColor(primitive.Color, Color.white);
        }
        button.gameObject.SetActive(primitive.Visible);
        return button.transform;
    }

    private Transform BuildContainer(Transform parent, ServerUiPrimitive primitive,
        IReadOnlyDictionary<string, float> positions)
    {
        RectTransform rect = NewRect(parent, primitive,
            primitive.Kind == "section" || primitive.Kind == "scroll");
        if (rect.TryGetComponent(out UnityEngine.UI.Image surface))
        {
            surface.color = ResolveColor(primitive.Color, new Color(.1f, .12f, .15f, .9f));
            surface.raycastTarget = primitive.Kind == "scroll";
        }
        if (primitive.Kind == "section")
        {
            TMP_Text heading = CreateText(rect, "Heading", primitive.Text, primitive.FontSize,
                "left", Color.white);
            Place((RectTransform)heading.transform, 12f, 5f, primitive.Width - 24f, 38f);
        }
        if (primitive.Kind == "list" || primitive.Kind == "row")
        {
            UnityEngine.UI.HorizontalOrVerticalLayoutGroup layout = primitive.Kind == "row"
                ? (UnityEngine.UI.HorizontalOrVerticalLayoutGroup)rect.gameObject.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>()
                : rect.gameObject.AddComponent<UnityEngine.UI.VerticalLayoutGroup>();
            layout.spacing = primitive.Spacing;
            int padding = Mathf.RoundToInt(primitive.Padding);
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            rect.gameObject.AddComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit =
                UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
        }
        if (primitive.Kind == "grid")
        {
            UnityEngine.UI.GridLayoutGroup grid = rect.gameObject.AddComponent<UnityEngine.UI.GridLayoutGroup>();
            grid.constraint = UnityEngine.UI.GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, primitive.Columns);
            float size = (primitive.Width - primitive.Spacing * (grid.constraintCount - 1)) / grid.constraintCount;
            grid.cellSize = new Vector2(size, size);
            grid.spacing = new Vector2(primitive.Spacing, primitive.Spacing);
            int padding = Mathf.RoundToInt(primitive.Padding);
            grid.padding = new RectOffset(padding, padding, padding, padding);
            rect.gameObject.AddComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit =
                UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
        }
        if (primitive.Kind != "scroll") return rect;
        UnityEngine.UI.ScrollRect scroll = rect.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();
        var viewportObject = ClientGameUiElementFactory.Create(rect, "Viewport", typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.RectMask2D));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        Stretch(viewport);
        viewportObject.GetComponent<UnityEngine.UI.Image>().color = new Color(1f, 1f, 1f, .001f);
        var contentObject = ClientGameUiElementFactory.Create(viewport, "Content",
            typeof(UnityEngine.UI.VerticalLayoutGroup), typeof(UnityEngine.UI.ContentSizeFitter));
        RectTransform content = (RectTransform)contentObject.transform;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(.5f, 1f);
        content.sizeDelta = Vector2.zero;
        UnityEngine.UI.VerticalLayoutGroup layout2 = contentObject.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
        layout2.spacing = primitive.Spacing;
        int scrollPadding = Mathf.RoundToInt(primitive.Padding);
        layout2.padding = new RectOffset(scrollPadding, scrollPadding, scrollPadding, scrollPadding);
        layout2.childControlWidth = false;
        layout2.childControlHeight = false;
        layout2.childForceExpandWidth = false;
        layout2.childForceExpandHeight = false;
        contentObject.GetComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit =
            UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        if (positions.TryGetValue(primitive.Id, out float previous))
            StartCoroutine(RestoreScroll(scroll, previous));
        scrolls.Add(primitive.Id, scroll);
        return content;
    }

    private static RectTransform NewRect(Transform parent, ServerUiPrimitive primitive, bool image = false)
    {
        GameObject value = image
            ? ClientGameUiElementFactory.Create(parent, primitive.Id, typeof(CanvasRenderer), typeof(UnityEngine.UI.Image))
            : ClientGameUiElementFactory.Create(parent, primitive.Id);
        RectTransform rect = (RectTransform)value.transform;
        Place(rect, primitive.X, primitive.Y, primitive.Width, primitive.Height);
        value.SetActive(primitive.Visible);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static IEnumerator RestoreScroll(UnityEngine.UI.ScrollRect scroll, float position)
    {
        yield return null;
        if (scroll == null) yield break;
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = position;
    }

    private void BindLists()
    {
        foreach (var rule in listRules)
        {
            if (!string.IsNullOrEmpty(rule.primitive.FilterInputId) &&
                inputs.TryGetValue(rule.primitive.FilterInputId, out TMP_InputField input))
                input.onValueChanged.AddListener(_ => ApplyListRule(rule.primitive, rule.content));
            ApplyListRule(rule.primitive, rule.content);
        }
    }

    private void ApplyListRule(ServerUiPrimitive primitive, Transform content)
    {
        if (content == null) return;
        string query = string.Empty;
        if (!string.IsNullOrEmpty(primitive.FilterInputId) &&
            inputs.TryGetValue(primitive.FilterInputId, out TMP_InputField input))
            query = input.text.Trim();
        var children = new List<Transform>();
        foreach (Transform child in content) children.Add(child);
        if (primitive.Sort == "text_asc" || primitive.Sort == "text_desc")
            children.Sort((left, right) =>
            {
                int order = string.Compare(DisplayText(left), DisplayText(right),
                    StringComparison.CurrentCultureIgnoreCase);
                return primitive.Sort == "text_desc" ? -order : order;
            });
        for (int index = 0; index < children.Count; index++)
            children[index].SetSiblingIndex(index);
        int matching = 0;
        foreach (Transform child in children)
        {
            bool visible = true;
            foreach (ServerUiPrimitive candidate in window.Primitives)
                if (candidate.Id == child.name) { visible = candidate.Visible; break; }
            foreach (ServerUiPrimitive candidate in window.ModalPrimitives)
                if (candidate.Id == child.name) { visible = candidate.Visible; break; }
            bool matches = query.Length == 0 || DisplayText(child).IndexOf(query,
                StringComparison.CurrentCultureIgnoreCase) >= 0;
            bool inPage = primitive.PageSize <= 0 ||
                (matching >= primitive.Page * primitive.PageSize &&
                 matching < (primitive.Page + 1) * primitive.PageSize);
            string platformOnly = null;
            foreach (ServerUiPrimitive candidate in window.Primitives)
                if (candidate.Id == child.name) { platformOnly = candidate.PlatformOnly; break; }
            foreach (ServerUiPrimitive candidate in window.ModalPrimitives)
                if (candidate.Id == child.name) { platformOnly = candidate.PlatformOnly; break; }
            visible &= MinecraftButtonFactory.MatchesPlatform(platformOnly);
            child.gameObject.SetActive(visible && matches && inPage);
            if (visible && matches) matching++;
        }
    }

    private static string DisplayText(Transform value)
    {
        TMP_Text[] labels = value.GetComponentsInChildren<TMP_Text>(true);
        if (labels.Length == 0) return value.name;
        var result = new System.Text.StringBuilder();
        foreach (TMP_Text label in labels) result.Append(label.text).Append(' ');
        return result.ToString();
    }

    private Transform BuildExtended(Transform parent, ServerUiPrimitive primitive)
    {
        RectTransform rect = NewRect(parent, primitive);
        switch (primitive.Kind)
        {
            case "spacer": break;
            case "divider":
                AddSurface(rect, ResolveColor(primitive.Color, new Color(1f, 1f, 1f, .3f)));
                break;
            case "image":
                UnityEngine.UI.Image image = AddSprite(rect, PrimitiveSprite(primitive.Asset),
                    ResolveColor(primitive.Color, Color.white));
                MinecraftGuiTheme.ApplyServerUiImage(image, primitive.Asset);
                image.color = ResolveColor(primitive.Color, Color.white);
                break;
            case "filled_image":
                BuildFilledImage(rect, primitive);
                break;
            case "item_icon": case "item_slot":
                BuildItem(rect, primitive);
                break;
            case "progress":
                BuildProgress(rect, primitive);
                break;
            case "compass":
                AddSprite(rect, PrimitiveSprite("meteor_arrow"), Color.white);
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition += new Vector2(primitive.Width * .5f, -primitive.Height * .5f);
                dynamicElements.Add((primitive, rect, null));
                break;
            case "stat_icons":
                BuildStatIcons(rect, primitive);
                break;
            case "timer": case "distance":
                TMP_Text dynamicText = AddLabel(rect, primitive.Text, primitive.FontSize, primitive.Align,
                    ResolveColor(primitive.Color, Color.white));
                dynamicElements.Add((primitive, rect, dynamicText));
                break;
            case "badge": case "notification": case "avatar":
                AddSurface(rect, ResolveColor(primitive.Color, new Color(.19f, .22f, .28f, .95f)));
                AddLabel(rect, primitive.Kind == "avatar" && string.IsNullOrEmpty(primitive.Text) ? "?" : primitive.Text,
                    primitive.FontSize, "center", Color.white);
                if (primitive.Kind == "notification" && primitive.DurationSeconds > 0f)
                    StartCoroutine(HideAfter(rect.gameObject, primitive.DurationSeconds));
                break;
            case "tabs": BuildTabs(rect, primitive); break;
            case "toggle": BuildToggle(rect, primitive); break;
            case "slider": BuildSlider(rect, primitive); break;
            case "stepper": BuildStepper(rect, primitive); break;
            case "dropdown": BuildDropdown(rect, primitive); break;
        }
        return rect;
    }

    private static UnityEngine.UI.Image AddSurface(RectTransform parent, Color color)
    {
        UnityEngine.UI.Image image = parent.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static UnityEngine.UI.Image AddSprite(RectTransform parent, Sprite sprite, Color color)
    {
        UnityEngine.UI.Image image = AddSurface(parent, color);
        image.sprite = sprite;
        image.preserveAspect = true;
        return image;
    }

    private static TMP_Text AddLabel(RectTransform parent, string value, float fontSize, string align, Color color)
    {
        TMP_Text label = CreateText(parent, "Label", value, fontSize, align, color);
        Stretch((RectTransform)label.transform);
        return label;
    }

    private static Sprite PrimitiveSprite(string asset) => MinecraftGuiTheme.GetServerUiSprite(asset);

    private void BuildItem(RectTransform rect, ServerUiPrimitive primitive)
    {
        if (primitive.Kind == "item_slot")
        {
            UnityEngine.UI.Image background = AddSurface(rect, Color.white);
            MinecraftGuiTheme.ApplySlot(background);
        }
        if (!string.IsNullOrEmpty(primitive.ContainerKind) && session is IInventoryActions actions &&
            TryContainer(primitive, out ContainerAddress address))
        {
            ContainerSlotView slot = ContainerSlotFactory.Create(rect,
                new ContainerSlotAddress(address, primitive.Slot), actions.Containers, actions,
                new ContainerSlotStyle(new Vector2(primitive.Width, primitive.Height),
                    Color.clear, Color.white, Mathf.Clamp(primitive.FontSize, 12f, 48f), false));
            ((RectTransform)slot.transform).anchoredPosition = Vector2.zero;
            InventorySlot slotInput = slot.GetComponent<InventorySlot>();
            if (primitive.Kind == "item_icon") slotInput.enabled = false;
            else
            {
                InfoPanel info = root.GetComponentInParent<Canvas>()?.GetComponent<InfoPanel>();
                if (info != null) info.BindSlot(slotInput, slot, !hudMode);
            }
            return;
        }
        var iconObject = ClientGameUiElementFactory.Create(rect, "Icon", typeof(CanvasRenderer), typeof(RawImage));
        RectTransform iconRect = (RectTransform)iconObject.transform;
        Stretch(iconRect);
        RawImage icon = iconObject.GetComponent<RawImage>();
        icon.raycastTarget = false;
        MinecraftItemGraphic.Apply(icon, (Items)primitive.ItemId, primitive.Components, Color.white);
        if (primitive.Count > 1)
        {
            TMP_Text count = AddLabel(rect, primitive.Count.ToString(), Mathf.Max(12f, primitive.FontSize),
                "right", Color.white);
            count.alignment = TextAlignmentOptions.BottomRight;
        }
    }

    private static bool TryContainer(ServerUiPrimitive primitive, out ContainerAddress address)
    {
        ContainerKind kind;
        switch (primitive.ContainerKind)
        {
            case "player_inventory": kind = ContainerKind.PlayerInventory; break;
            case "player_equipment": kind = ContainerKind.PlayerEquipment; break;
            case "chest": kind = ContainerKind.Chest; break;
            case "furnace": kind = ContainerKind.Furnace; break;
            default: address = default; return false;
        }
        address = new ContainerAddress(kind, primitive.ContainerId);
        return true;
    }

    private static void BuildProgress(RectTransform rect, ServerUiPrimitive primitive)
    {
        AddSurface(rect, new Color(.07f, .08f, .1f, 1f));
        var fillObject = ClientGameUiElementFactory.Create(rect, "Fill", typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
        RectTransform fillRect = (RectTransform)fillObject.transform;
        Stretch(fillRect);
        UnityEngine.UI.Image fill = fillObject.GetComponent<UnityEngine.UI.Image>();
        fill.color = ResolveColor(primitive.Color, new Color(.4f, .8f, .4f, 1f));
        fillRect.anchorMax = new Vector2(Mathf.InverseLerp(primitive.Min, primitive.Max,
            primitive.Value), 1f);
        fill.raycastTarget = false;
    }

    private static void BuildFilledImage(RectTransform rect, ServerUiPrimitive primitive)
    {
        AddSprite(rect, PrimitiveSprite(primitive.Asset), Color.white);
        var fillObject = ClientGameUiElementFactory.Create(rect, "Fill", typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
        RectTransform fillRect = (RectTransform)fillObject.transform;
        Stretch(fillRect);
        UnityEngine.UI.Image fill = fillObject.GetComponent<UnityEngine.UI.Image>();
        fill.raycastTarget = false;
        rect.gameObject.AddComponent<ServerPrimitiveFilledImage>().Configure(primitive, fill);
    }

    private static void BuildStatIcons(RectTransform rect, ServerUiPrimitive primitive)
    {
        int count = Mathf.Clamp(Mathf.CeilToInt(primitive.Max - primitive.Min), 1, 20);
        float side = Mathf.Min(primitive.Height, primitive.Width / count);
        Sprite empty = null, full = PrimitiveSprite(primitive.Asset), half = null;
        switch (primitive.Asset)
        {
            case "heart": MinecraftGuiTheme.TryGetHeartSprites(out empty, out full, out half); break;
            case "armor": MinecraftGuiTheme.TryGetArmorSprites(out empty, out full, out half); break;
            case "hunger": MinecraftGuiTheme.TryGetHungerSprites(out empty, out full); break;
        }
        for (int index = 0; index < count; index++)
        {
            var icon = ClientGameUiElementFactory.Create(rect, "Icon" + index, typeof(CanvasRenderer),
                typeof(UnityEngine.UI.Image));
            RectTransform item = (RectTransform)icon.transform;
            Place(item, index * side, 0f, side, side);
            UnityEngine.UI.Image image = icon.GetComponent<UnityEngine.UI.Image>();
            float remaining = primitive.Value - primitive.Min - index;
            image.sprite = remaining >= 1f ? full : remaining >= .5f && half != null ? half : empty ?? full;
            image.color = remaining > 0f || empty != null ? Color.white : new Color(1f, 1f, 1f, .25f);
            image.preserveAspect = true;
            image.raycastTarget = false;
        }
    }

    private static IEnumerator HideAfter(GameObject value, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        if (value != null) value.SetActive(false);
    }

    private static UnityEngine.UI.Button ChildButton(Transform parent, string id, string text,
        Action action, float x, float y, float width, float height)
    {
        UnityEngine.UI.Button button = MinecraftButtonFactory.Create(parent, id,
            () => action?.Invoke(), text, null, new Vector2(width, height));
        Place((RectTransform)button.transform, x, y, width, height);
        return button;
    }

    private void BuildTabs(RectTransform rect, ServerUiPrimitive primitive)
    {
        float width = primitive.Width / primitive.Options.Length;
        for (int index = 0; index < primitive.Options.Length; index++)
        {
            int selected = index;
            UnityEngine.UI.Button button = ChildButton(rect, "Tab" + index, OptionLabel(primitive, index),
                () => Activate(primitive, primitive.Options[selected]), index * width, 0f, width, primitive.Height);
            button.interactable = primitive.Enabled && !primitive.Pending && index != primitive.SelectedIndex;
        }
    }

    private void BuildToggle(RectTransform rect, ServerUiPrimitive primitive)
    {
        UnityEngine.UI.Button button = ChildButton(rect, "Toggle",
            (primitive.Value > 0f ? "☑ " : "□ ") + primitive.Text,
            () => Activate(primitive, primitive.Value > 0f ? "false" : "true"),
            0f, 0f, primitive.Width, primitive.Height);
        button.interactable = primitive.Enabled && !primitive.Pending;
    }

    private void BuildSlider(RectTransform rect, ServerUiPrimitive primitive)
    {
        AddSurface(rect, new Color(.07f, .08f, .1f, 1f));
        var fillObject = ClientGameUiElementFactory.Create(rect, "Fill", typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
        RectTransform fillRect = (RectTransform)fillObject.transform;
        Stretch(fillRect);
        fillObject.GetComponent<UnityEngine.UI.Image>().color =
            ResolveColor(primitive.Color, new Color(.35f, .65f, .9f, 1f));
        var handleObject = ClientGameUiElementFactory.Create(rect, "Handle", typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image));
        RectTransform handle = (RectTransform)handleObject.transform;
        handle.anchorMin = handle.anchorMax = handle.pivot = new Vector2(.5f, .5f);
        handle.sizeDelta = new Vector2(24f, primitive.Height);
        handleObject.GetComponent<UnityEngine.UI.Image>().color = Color.white;
        UnityEngine.UI.Slider slider = rect.gameObject.AddComponent<UnityEngine.UI.Slider>();
        slider.fillRect = fillRect;
        slider.handleRect = handle;
        slider.targetGraphic = handleObject.GetComponent<UnityEngine.UI.Image>();
        slider.minValue = primitive.Min;
        slider.maxValue = primitive.Max;
        slider.value = primitive.Value;
        slider.interactable = primitive.Enabled && !primitive.Pending;
        slider.onValueChanged.AddListener(value =>
        {
            float snapped = primitive.Min + Mathf.Round((value - primitive.Min) / primitive.Step) * primitive.Step;
            pendingInputAction = primitive.ActionId;
            pendingInputText = snapped.ToString("G9", System.Globalization.CultureInfo.InvariantCulture);
            pendingInputAt = Time.unscaledTime + .3f;
        });
    }

    private void BuildStepper(RectTransform rect, ServerUiPrimitive primitive)
    {
        float buttonWidth = Mathf.Min(primitive.Height, primitive.Width * .25f);
        UnityEngine.UI.Button minus = ChildButton(rect, "Minus", "−",
            () => Activate(primitive, (primitive.Value - primitive.Step).ToString("G9",
                System.Globalization.CultureInfo.InvariantCulture)), 0f, 0f, buttonWidth, primitive.Height);
        minus.interactable = primitive.Enabled && !primitive.Pending && primitive.Value - primitive.Step >= primitive.Min;
        TMP_Text label = CreateText(rect, "Value", primitive.Text + " " + primitive.Value.ToString("G9",
            System.Globalization.CultureInfo.InvariantCulture), primitive.FontSize, "center", Color.white);
        Place((RectTransform)label.transform, buttonWidth, 0f, primitive.Width - 2f * buttonWidth,
            primitive.Height);
        UnityEngine.UI.Button plus = ChildButton(rect, "Plus", "+",
            () => Activate(primitive, (primitive.Value + primitive.Step).ToString("G9",
                System.Globalization.CultureInfo.InvariantCulture)), primitive.Width - buttonWidth, 0f,
            buttonWidth, primitive.Height);
        plus.interactable = primitive.Enabled && !primitive.Pending && primitive.Value + primitive.Step <= primitive.Max;
    }

    private void BuildDropdown(RectTransform rect, ServerUiPrimitive primitive)
    {
        var popup = ClientGameUiElementFactory.Create(rect, "Options", typeof(CanvasRenderer),
            typeof(UnityEngine.UI.Image));
        RectTransform popupRect = (RectTransform)popup.transform;
        Place(popupRect, 0f, primitive.Height, primitive.Width,
            primitive.Height * primitive.Options.Length);
        popup.GetComponent<UnityEngine.UI.Image>().color = new Color(.13f, .15f, .19f, 1f);
        for (int index = 0; index < primitive.Options.Length; index++)
        {
            int selected = index;
            ChildButton(popupRect, "Option" + index, OptionLabel(primitive, index), () =>
            {
                popup.SetActive(false);
                Activate(primitive, primitive.Options[selected]);
            }, 0f, index * primitive.Height, primitive.Width, primitive.Height);
        }
        popup.SetActive(false);
        UnityEngine.UI.Button opener = ChildButton(rect, "Open", OptionLabel(primitive, primitive.SelectedIndex) + " ▾",
            () => popup.SetActive(!popup.activeSelf), 0f, 0f, primitive.Width, primitive.Height);
        opener.interactable = primitive.Enabled && !primitive.Pending;
        popup.transform.SetAsLastSibling();
    }

    private static string OptionLabel(ServerUiPrimitive primitive, int index)
    {
        if (index >= primitive.OptionsRu.Length || index >= primitive.OptionsEn.Length)
            return primitive.Options[index];
        return GameLocalization.Select(primitive.OptionsRu[index], primitive.OptionsEn[index]);
    }

    private void UpdateDynamicElements()
    {
        if (!IsOpen) return;
        if (player == null) player = UnityEngine.Object.FindAnyObjectByType<Player>()?.transform;
        foreach (var item in dynamicElements)
        {
            ServerUiPrimitive primitive = item.primitive;
            if (item.rect == null) continue;
            if (primitive.Kind == "timer" && item.label != null)
            {
                long remainingMs = Math.Max(0L, primitive.EndsAt - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                long seconds = (remainingMs + 999L) / 1000L;
                item.label.text = string.Format("{0}{1:00}:{2:00}", primitive.Text,
                    seconds / 60L, seconds % 60L);
            }
            else if (player != null && (primitive.Kind == "compass" || primitive.Kind == "distance"))
            {
                Vector3 delta = new Vector3(primitive.TargetX - player.position.x, 0f,
                    primitive.TargetZ - player.position.z);
                if (primitive.Kind == "distance" && item.label != null)
                {
                    string distance = Mathf.RoundToInt(delta.magnitude).ToString();
                    item.label.text = primitive.Text.Contains("{distance}")
                        ? primitive.Text.Replace("{distance}", distance)
                        : primitive.Text + distance + " м";
                }
                else if (primitive.Kind == "compass")
                {
                    Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
                    if (delta.sqrMagnitude > 1f && forward.sqrMagnitude > .01f)
                        item.rect.localRotation = Quaternion.Euler(0f, 0f,
                            -Vector3.SignedAngle(forward, delta, Vector3.up));
                }
            }
        }
    }

    private void Activate(ServerUiPrimitive primitive, string overrideSelection = null)
    {
        if (primitive == null) return;
        if (primitive.Behavior == "navigate")
        {
            navigate?.Invoke(primitive.TargetWindowId);
            return;
        }
        if (primitive.Behavior != "server") return;
        string selection = overrideSelection ?? primitive.Selection ?? string.Empty;
        if (!string.IsNullOrEmpty(primitive.InputId))
        {
            if (!inputs.TryGetValue(primitive.InputId, out TMP_InputField input) || input == null) return;
            selection = input.text.Trim();
            if (primitive.Required && selection.Length == 0) return;
        }
        session.InvokeServerUiAction(window.Id, window.Revision, primitive.ActionId, selection);
    }

    private ServerUiPrimitive FindPrimitive(string id)
    {
        IReadOnlyList<ServerUiPrimitive> active = window.ModalPrimitives.Count > 0
            ? window.ModalPrimitives : window.Primitives;
        foreach (ServerUiPrimitive primitive in active)
            if (primitive.Id == id) return primitive;
        return null;
    }

    private bool CanPatch(ServerUiWindow next)
    {
        if (!SameChromeStyle(window.TitleStyle, next.TitleStyle) ||
            !SameChromeStyle(window.CloseStyle, next.CloseStyle) ||
            window.ModalColor != next.ModalColor ||
            window.WindowAnchor != next.WindowAnchor || window.WindowX != next.WindowX ||
            window.WindowY != next.WindowY || window.CanvasWidth != next.CanvasWidth ||
            window.CanvasHeight != next.CanvasHeight) return false;
        if (root.Find("Title") == null ||
            rendered.Count != window.Primitives.Count + window.ModalPrimitives.Count) return false;
        if (window.Primitives.Count != next.Primitives.Count ||
            window.ModalPrimitives.Count != next.ModalPrimitives.Count) return false;
        return LayerCanPatch(window.Primitives, next.Primitives) &&
            LayerCanPatch(window.ModalPrimitives, next.ModalPrimitives);
    }

    private static bool ReconciledLeaf(ServerUiPrimitive primitive) =>
        (primitive.Kind == "text" || primitive.Kind == "button" || primitive.Kind == "panel" ||
         primitive.Kind == "image") && string.IsNullOrEmpty(primitive.Tooltip);

    private bool TryReconcileLeaves(ServerUiWindow next)
    {
        if (window.ModalPrimitives.Count != 0 || next.ModalPrimitives.Count != 0 ||
            !SameChromeStyle(window.TitleStyle, next.TitleStyle) ||
            !SameChromeStyle(window.CloseStyle, next.CloseStyle) ||
            window.ModalColor != next.ModalColor || window.WindowAnchor != next.WindowAnchor ||
            window.WindowX != next.WindowX || window.WindowY != next.WindowY ||
            window.CanvasWidth != next.CanvasWidth || window.CanvasHeight != next.CanvasHeight ||
            root.Find("Title") == null || rendered.Count != window.Primitives.Count) return false;
        var oldById = new Dictionary<string, ServerUiPrimitive>(StringComparer.Ordinal);
        var nextById = new Dictionary<string, ServerUiPrimitive>(StringComparer.Ordinal);
        foreach (ServerUiPrimitive primitive in window.Primitives) oldById.Add(primitive.Id, primitive);
        foreach (ServerUiPrimitive primitive in next.Primitives) nextById.Add(primitive.Id, primitive);
        var unchangedBefore = new List<ServerUiPrimitive>();
        var unchangedAfter = new List<ServerUiPrimitive>();
        foreach (ServerUiPrimitive primitive in next.Primitives)
        {
            if (oldById.TryGetValue(primitive.Id, out ServerUiPrimitive previous))
            {
                unchangedBefore.Add(previous);
                unchangedAfter.Add(primitive);
                continue;
            }
            if (!ReconciledLeaf(primitive) ||
                (!string.IsNullOrEmpty(primitive.ParentId) && !oldById.ContainsKey(primitive.ParentId)))
                return false;
        }
        if (!LayerCanPatch(unchangedBefore, unchangedAfter)) return false;
        foreach (ServerUiPrimitive primitive in window.Primitives)
        {
            if (nextById.ContainsKey(primitive.Id)) continue;
            if (!ReconciledLeaf(primitive)) return false;
            foreach (ServerUiPrimitive child in window.Primitives)
                if (child.ParentId == primitive.Id) return false;
        }
        foreach (ServerUiPrimitive primitive in next.Primitives)
            if (!oldById.ContainsKey(primitive.Id))
                foreach (ServerUiPrimitive child in next.Primitives)
                    if (child.ParentId == primitive.Id) return false;

        ServerUiWindow previousWindow = window;
        window = next;
        TMP_Text heading = root.Find("Title")?.GetComponent<TMP_Text>();
        string titleText = next.TitleStyle?.Text ?? next.Title;
        if (heading != null && heading.text != titleText) heading.text = titleText;
        foreach (ServerUiPrimitive primitive in previousWindow.Primitives)
        {
            if (nextById.ContainsKey(primitive.Id)) continue;
            Transform removed = rendered[primitive.Id];
            rendered.Remove(primitive.Id);
            removed.gameObject.SetActive(false);
            Destroy(removed.gameObject);
        }
        foreach (ServerUiPrimitive primitive in next.Primitives)
        {
            if (oldById.ContainsKey(primitive.Id)) continue;
            Transform parent = string.IsNullOrEmpty(primitive.ParentId) ? root : rendered[primitive.ParentId];
            Transform created = BuildPrimitive(parent, primitive,
                new Dictionary<string, string>(), new Dictionary<string, float>());
            ApplyPrimitiveStyle(created, primitive);
            rendered.Add(primitive.Id, created);
        }
        PatchLayer(unchangedBefore, unchangedAfter);
        foreach (ServerUiPrimitive primitive in next.Primitives)
            if (rendered.TryGetValue(primitive.Id, out Transform value) && value != null)
                value.SetAsLastSibling();
        foreach (var rule in listRules)
            ApplyListRule(rule.primitive, rule.content);
        RefreshPlatformVisibility();
        return true;
    }

    private static bool SameChromeStyle(ServerUiChromeStyle a, ServerUiChromeStyle b)
    {
        if (a == null || b == null) return a == b;
        return a.Anchor == b.Anchor && a.Pivot == b.Pivot && a.X == b.X && a.Y == b.Y &&
            a.Width == b.Width && a.Height == b.Height && a.FontSize == b.FontSize &&
            a.Padding == b.Padding && a.Align == b.Align && a.Color == b.Color &&
            a.BackgroundColor == b.BackgroundColor && a.FontStyle == b.FontStyle &&
            a.VerticalAlign == b.VerticalAlign && a.Asset == b.Asset && a.Text == b.Text &&
            a.Hidden == b.Hidden && a.AutoSize == b.AutoSize && a.MinFontSize == b.MinFontSize;
    }

    private static bool LayerCanPatch(IReadOnlyList<ServerUiPrimitive> previous,
        IReadOnlyList<ServerUiPrimitive> next)
    {
        for (int index = 0; index < next.Count; index++)
        {
            ServerUiPrimitive a = previous[index], b = next[index];
            if (ReferenceEquals(a, b)) continue;
            bool visual = a.Kind == "text" || a.Kind == "button" || a.Kind == "panel" ||
                a.Kind == "image" || a.Kind == "filled_image" || a.Kind == "item_icon";
            bool text = a.Kind == "text" || a.Kind == "button";
            bool image = a.Kind == "image" || a.Kind == "filled_image" || a.Kind == "button";
            bool item = a.Kind == "item_icon" && string.IsNullOrEmpty(a.ContainerKind);
            if (a.Id != b.Id || a.Kind != b.Kind || a.ParentId != b.ParentId ||
                (!visual && (a.X != b.X || a.Y != b.Y || a.Width != b.Width ||
                    a.Height != b.Height || a.Anchor != b.Anchor || a.Pivot != b.Pivot)) ||
                (!text && (a.FontSize != b.FontSize || a.Align != b.Align)) ||
                a.AutoSize != b.AutoSize || a.MinFontSize != b.MinFontSize ||
                (!image && a.Asset != b.Asset) ||
                (!item && (a.ItemId != b.ItemId || a.Count != b.Count ||
                    !SameComponents(a.Components, b.Components))) ||
                (item && (a.Count > 1) != (b.Count > 1)) ||
                a.ContainerKind != b.ContainerKind || a.ContainerId != b.ContainerId || a.Slot != b.Slot ||
                a.Columns != b.Columns || a.Spacing != b.Spacing ||
                a.FilterInputId != b.FilterInputId || a.Sort != b.Sort ||
                a.Page != b.Page || a.PageSize != b.PageSize ||
                (a.Kind != "filled_image" && (a.Min != b.Min || a.Max != b.Max)) ||
                a.Step != b.Step || a.InputType != b.InputType ||
                a.MaxLength != b.MaxLength || a.ChangeActionId != b.ChangeActionId ||
                a.Behavior != b.Behavior || a.TargetWindowId != b.TargetWindowId ||
                a.ActionId != b.ActionId || a.InputId != b.InputId ||
                (a.Kind != "button" && a.Selection != b.Selection) ||
                a.Required != b.Required || a.Pending != b.Pending ||
                a.Tooltip != b.Tooltip || a.Error != b.Error ||
                a.TextColor != b.TextColor ||
                (a.Kind != "filled_image" && a.BackgroundColor != b.BackgroundColor) ||
                a.FontStyle != b.FontStyle || a.FontRole != b.FontRole ||
                a.VerticalAlign != b.VerticalAlign ||
                a.Padding != b.Padding ||
                a.Options.Length != b.Options.Length || a.OptionsRu.Length != b.OptionsRu.Length ||
                a.OptionsEn.Length != b.OptionsEn.Length) return false;
            if (a.Kind == "button" && string.IsNullOrEmpty(a.Text) != string.IsNullOrEmpty(b.Text))
                return false;
            for (int option = 0; option < a.Options.Length; option++)
                if (a.Options[option] != b.Options[option]) return false;
            for (int option = 0; option < a.OptionsRu.Length; option++)
                if (a.OptionsRu[option] != b.OptionsRu[option] ||
                    a.OptionsEn[option] != b.OptionsEn[option]) return false;
            if (!text && a.Kind != "panel" && a.Kind != "image" &&
                a.Kind != "filled_image" &&
                (a.Text != b.Text || a.Color != b.Color || a.Enabled != b.Enabled ||
                 a.Value != b.Value || a.SelectedIndex != b.SelectedIndex ||
                 a.EndsAt != b.EndsAt || a.TargetX != b.TargetX || a.TargetZ != b.TargetZ ||
                 a.Visible != b.Visible)) return false;
            if (a.Kind == "panel" || a.Kind == "image" || text)
                if (a.Value != b.Value || a.SelectedIndex != b.SelectedIndex ||
                    a.EndsAt != b.EndsAt || a.TargetX != b.TargetX || a.TargetZ != b.TargetZ)
                    return false;
        }
        return true;
    }

    private static bool SameComponents(ItemComponents a, ItemComponents b) =>
        a == null ? b == null : b != null && a.ContentEquals(b);

    private void Patch(ServerUiWindow next)
    {
        ServerUiWindow previous = window;
        window = next;
        TMP_Text heading = root.Find("Title")?.GetComponent<TMP_Text>();
        string titleText = next.TitleStyle?.Text ?? next.Title;
        if (heading != null && heading.text != titleText) heading.text = titleText;
        PatchLayer(previous.Primitives, next.Primitives);
        PatchLayer(previous.ModalPrimitives, next.ModalPrimitives);
        foreach (var rule in listRules)
            if (!string.IsNullOrEmpty(rule.primitive.FilterInputId) ||
                (!string.IsNullOrEmpty(rule.primitive.Sort) && rule.primitive.Sort != "none"))
                ApplyListRule(rule.primitive, rule.content);
        RefreshPlatformVisibility();
    }

    private void RefreshPlatformVisibility()
    {
        if (window == null) return;
        foreach (ServerUiPrimitive primitive in window.Primitives)
            if (rendered.TryGetValue(primitive.Id, out Transform element) && element != null)
                element.gameObject.SetActive(primitive.Visible &&
                    MinecraftButtonFactory.MatchesPlatform(primitive.PlatformOnly));
        foreach (ServerUiPrimitive primitive in window.ModalPrimitives)
            if (rendered.TryGetValue(primitive.Id, out Transform element) && element != null)
                element.gameObject.SetActive(primitive.Visible &&
                    MinecraftButtonFactory.MatchesPlatform(primitive.PlatformOnly));
        foreach (var rule in listRules) ApplyListRule(rule.primitive, rule.content);
    }

    private void PatchLayer(IReadOnlyList<ServerUiPrimitive> previous,
        IReadOnlyList<ServerUiPrimitive> primitives)
    {
        for (int index = 0; index < primitives.Count; index++)
        {
            ServerUiPrimitive before = previous[index], primitive = primitives[index];
            if (ReferenceEquals(before, primitive)) continue;
            if (!rendered.TryGetValue(primitive.Id, out Transform target) || target == null) continue;
            if (before.Visible != primitive.Visible || before.PlatformOnly != primitive.PlatformOnly)
                target.gameObject.SetActive(primitive.Visible &&
                    MinecraftButtonFactory.MatchesPlatform(primitive.PlatformOnly));
            if (target is RectTransform rect && (primitive.Kind == "text" ||
                primitive.Kind == "button" || primitive.Kind == "panel" ||
                primitive.Kind == "image" || primitive.Kind == "filled_image" ||
                primitive.Kind == "item_icon") &&
                (before.X != primitive.X || before.Y != primitive.Y ||
                 before.Width != primitive.Width || before.Height != primitive.Height ||
                 before.Anchor != primitive.Anchor || before.Pivot != primitive.Pivot))
                Place(rect, primitive.X, primitive.Y, primitive.Width, primitive.Height,
                    primitive.Anchor, primitive.Pivot);
            if (primitive.Kind == "text")
            {
                TMP_Text text = target.GetComponent<TMP_Text>();
                if (text != null)
                {
                    if (before.Text != primitive.Text) text.text = primitive.Text;
                    if (before.FontSize != primitive.FontSize)
                    {
                        text.fontSize = primitive.FontSize;
                        if (primitive.AutoSize) text.fontSizeMax = primitive.FontSize;
                    }
                    if (before.Align != primitive.Align) text.alignment = TextAlignment(primitive.Align);
                    if (before.Color != primitive.Color)
                        text.color = ResolveColor(primitive.TextColor ?? primitive.Color, Color.white);
                }
            }
            else if (primitive.Kind == "panel")
            {
                UnityEngine.UI.Image image = target.GetComponent<UnityEngine.UI.Image>();
                if (image != null && before.Color != primitive.Color)
                    image.color = ResolveColor(primitive.Color, new Color(.12f, .14f, .18f, .9f));
            }
            else if (primitive.Kind == "button")
            {
                UnityEngine.UI.Button button = target.GetComponent<UnityEngine.UI.Button>();
                if (button != null && before.Enabled != primitive.Enabled)
                    button.interactable = primitive.Enabled && !primitive.Pending;
                UnityEngine.UI.Image image = target.GetComponent<UnityEngine.UI.Image>();
                if (image != null)
                {
                    if (before.Asset != primitive.Asset)
                    {
                        if (!string.IsNullOrEmpty(primitive.Asset))
                            MinecraftGuiTheme.ApplyServerUiImage(image, primitive.Asset);
                        else MinecraftGuiTheme.ApplyButtonSurface(image);
                    }
                    if (before.BackgroundColor != primitive.BackgroundColor)
                        image.color = ResolveColor(primitive.BackgroundColor, Color.white);
                }
                TMP_Text text = target.Find("Text")?.GetComponent<TMP_Text>();
                if (text != null)
                {
                    if (before.Text != primitive.Text) text.text = primitive.Text;
                    if (before.FontSize != primitive.FontSize)
                    {
                        text.fontSize = primitive.FontSize;
                        if (primitive.AutoSize) text.fontSizeMax = primitive.FontSize;
                    }
                    if (before.Align != primitive.Align) text.alignment = TextAlignment(primitive.Align);
                    if (before.Color != primitive.Color)
                        text.color = ResolveColor(primitive.TextColor ?? primitive.Color, Color.white);
                }
            }
            else if (primitive.Kind == "image")
            {
                UnityEngine.UI.Image image = target.GetComponent<UnityEngine.UI.Image>();
                if (image != null && (before.Asset != primitive.Asset || before.Color != primitive.Color))
                {
                    if (before.Asset != primitive.Asset)
                        MinecraftGuiTheme.ApplyServerUiImage(image, primitive.Asset);
                    image.color = ResolveColor(primitive.Color, Color.white);
                }
            }
            else if (primitive.Kind == "filled_image")
            {
                ServerPrimitiveFilledImage meter = target.GetComponent<ServerPrimitiveFilledImage>();
                if (meter != null) meter.Configure(primitive);
            }
            else if (primitive.Kind == "item_icon" && string.IsNullOrEmpty(primitive.ContainerKind))
            {
                RawImage image = target.GetComponentInChildren<RawImage>(true);
                if (image != null && (before.ItemId != primitive.ItemId ||
                    !SameComponents(before.Components, primitive.Components)))
                    MinecraftItemGraphic.Apply(image, (Items)primitive.ItemId,
                        primitive.Components, Color.white);
                if (primitive.Count > 1 && before.Count != primitive.Count)
                {
                    TMP_Text count = target.GetComponentInChildren<TMP_Text>(true);
                    if (count != null) count.text = primitive.Count.ToString();
                }
            }
        }
    }

    private static TextAlignmentOptions TextAlignment(string align) =>
        align == "center" ? TextAlignmentOptions.Center :
        align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;

    private void Refresh()
    {
        if (window == null) return;
        forceRebuild = true;
        try { Apply(window); }
        finally { forceRebuild = false; }
    }

    private void Update()
    {
        UpdateDynamicElements();
        if (pendingInputAction == null || Time.unscaledTime < pendingInputAt || window == null || !IsOpen) return;
        string action = pendingInputAction;
        string value = pendingInputText;
        pendingInputAction = null;
        session.InvokeServerUiAction(window.Id, window.Revision, action, value);
    }

    private IEnumerator RestoreFocus(TMP_InputField input, int caret)
    {
        yield return null;
        if (input == null || !IsOpen || window.ModalPrimitives.Count > 0) yield break;
        EventSystem.current?.SetSelectedGameObject(input.gameObject);
        input.ActivateInputField();
        input.caretPosition = Mathf.Clamp(caret, 0, input.text.Length);
    }

    private static TMP_Text CreateText(Transform parent, string name, string value, float fontSize,
        string align, Color color)
    {
        var target = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TextMeshProUGUI label = target.GetComponent<TextMeshProUGUI>();
        label.text = value ?? string.Empty;
        label.fontSize = fontSize;
        label.alignment = align == "center" ? TextAlignmentOptions.Center :
            align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        label.color = color;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        return label;
    }

    private static void ApplyPrimitiveStyle(Transform target, ServerUiPrimitive primitive)
    {
        if (target is RectTransform rect && (primitive.Anchor != null || primitive.Pivot != null))
            Place(rect, primitive.X, primitive.Y, primitive.Width, primitive.Height,
                primitive.Anchor, primitive.Pivot);
        UnityEngine.UI.Image image = target.GetComponent<UnityEngine.UI.Image>();
        if (image != null && primitive.Kind == "button" && !string.IsNullOrEmpty(primitive.Asset))
            MinecraftGuiTheme.ApplyServerUiImage(image, primitive.Asset);
        if (image != null && primitive.BackgroundColor != null)
            image.color = ResolveColor(primitive.BackgroundColor, image.color);
        if (primitive.TextColor != null || primitive.FontStyle != null || primitive.FontRole != null ||
            primitive.VerticalAlign != null || primitive.Padding > 0f ||
            primitive.AutoSize || primitive.MinFontSize > 0f)
        {
            foreach (TMP_Text label in target.GetComponentsInChildren<TMP_Text>(true))
            {
                if (primitive.TextColor != null)
                    label.color = ResolveColor(primitive.TextColor, label.color);
                if (primitive.FontRole == "body") MinecraftTypography.ApplyBody(label);
                else if (primitive.FontRole == "emphasis") MinecraftTypography.ApplyEmphasis(label);
                else if (primitive.FontRole == "strong") MinecraftTypography.ApplyStrong(label);
                else if (primitive.FontStyle == "normal" || primitive.FontStyle == "italic")
                    MinecraftTypography.ApplyBody(label);
                else if (primitive.FontStyle == "bold") MinecraftTypography.ApplyStrong(label);
                if (primitive.FontStyle == "bold") label.fontStyle = FontStyles.Bold;
                else if (primitive.FontStyle == "italic") label.fontStyle = FontStyles.Italic;
                else if (primitive.FontStyle == "normal") label.fontStyle = FontStyles.Normal;
                label.enableAutoSizing = primitive.AutoSize;
                if (primitive.AutoSize)
                {
                    label.fontSizeMin = primitive.MinFontSize >= 12f ? primitive.MinFontSize : 12f;
                    label.fontSizeMax = primitive.FontSize;
                }
                if (primitive.Padding > 0f && primitive.Kind != "input")
                    label.margin = Vector4.one * primitive.Padding;
                if (primitive.VerticalAlign == "top") label.verticalAlignment = VerticalAlignmentOptions.Top;
                else if (primitive.VerticalAlign == "bottom") label.verticalAlignment = VerticalAlignmentOptions.Bottom;
                else if (primitive.VerticalAlign == "middle") label.verticalAlignment = VerticalAlignmentOptions.Middle;
            }
        }
    }

    public static Vector2 AnchorPoint(string value)
    {
        switch (value)
        {
            case "top_center": return new Vector2(.5f, 1f);
            case "top_right": return Vector2.one;
            case "center_left": return new Vector2(0f, .5f);
            case "center": return new Vector2(.5f, .5f);
            case "center_right": return new Vector2(1f, .5f);
            case "bottom_left": return Vector2.zero;
            case "bottom_center": return new Vector2(.5f, 0f);
            case "bottom_right": return new Vector2(1f, 0f);
            default: return new Vector2(0f, 1f);
        }
    }

    public static void Place(RectTransform rect, float x, float y, float width, float height,
        string anchor, string pivot)
    {
        rect.anchorMin = rect.anchorMax = AnchorPoint(anchor);
        rect.pivot = AnchorPoint(pivot ?? anchor);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        Place(rect, x, y, width, height, null, null);
    }

    private static Color ResolveColor(string value, Color fallback) =>
        !string.IsNullOrEmpty(value) && ColorUtility.TryParseHtmlString(value, out Color color) ? color : fallback;

    private void OnDestroy()
    {
        bindings.Dispose();
    }
}

public sealed class ServerPrimitiveTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerClickHandler
{
    private InfoPanel info;
    private RectTransform anchor;
    private string content;
    private bool tapToShow;

    public void Initialize(InfoPanel owner, RectTransform rect, string text, bool allowTap)
    {
        info = owner;
        anchor = rect;
        content = text;
        tapToShow = allowTap;
    }

    public void OnPointerEnter(PointerEventData _)
    {
        if (!MobileGameplayControls.UsesTouchControls()) Show();
    }

    public void OnPointerExit(PointerEventData _)
    {
        if (!MobileGameplayControls.UsesTouchControls()) info?.HideDescription();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (tapToShow && MobileGameplayControls.UsesTouchControls() &&
            eventData.button == PointerEventData.InputButton.Left && !eventData.dragging) Show();
    }

    private void Show() => info?.ShowDescriptionAtSlotCorner(content, anchor,
        InfoPanel.Corner.TopRight, new Vector2(0f, -8f));
}

/// <summary>Animates a server-defined sprite fill without interpreting the window or asset.</summary>
public sealed class ServerPrimitiveFilledImage : MonoBehaviour
{
    private UnityEngine.UI.Image background;
    private UnityEngine.UI.Image fill;
    private float value, min, max, fillRate, receivedAt;

    public void Configure(ServerUiPrimitive primitive, UnityEngine.UI.Image fillImage = null)
    {
        background ??= GetComponent<UnityEngine.UI.Image>();
        fill = fillImage != null ? fillImage : fill;
        if (background == null || fill == null) return;
        Sprite sprite = MinecraftGuiTheme.GetServerUiSprite(primitive.Asset);
        background.sprite = sprite;
        background.type = UnityEngine.UI.Image.Type.Simple;
        background.preserveAspect = true;
        background.raycastTarget = false;
        background.color = ResolveColor(primitive.BackgroundColor, new Color(1f, 1f, 1f, .28f));
        fill.sprite = sprite;
        fill.type = UnityEngine.UI.Image.Type.Filled;
        fill.preserveAspect = true;
        fill.color = ResolveColor(primitive.Color, Color.white);
        fill.fillMethod = primitive.FillDirection == "bottom_to_top" ||
            primitive.FillDirection == "top_to_bottom"
            ? UnityEngine.UI.Image.FillMethod.Vertical : UnityEngine.UI.Image.FillMethod.Horizontal;
        fill.fillOrigin = primitive.FillDirection == "right_to_left" ||
            primitive.FillDirection == "top_to_bottom" ? 1 : 0;
        value = primitive.Value;
        min = primitive.Min;
        max = primitive.Max;
        fillRate = primitive.FillRate;
        receivedAt = Time.unscaledTime;
        UpdateFill();
    }

    private void Update() => UpdateFill();

    private void UpdateFill()
    {
        if (fill == null) return;
        float current = Mathf.Clamp(value + fillRate * (Time.unscaledTime - receivedAt), min, max);
        fill.fillAmount = Mathf.InverseLerp(min, max, current);
    }

    private static Color ResolveColor(string value, Color fallback) =>
        !string.IsNullOrEmpty(value) && ColorUtility.TryParseHtmlString(value, out Color color)
            ? color : fallback;
}
#endif
