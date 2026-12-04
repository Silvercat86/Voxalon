using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Owns the product's screen-space UI root and restores global cursor state on teardown.</summary>
public sealed partial class ClientGameUiService : MonoBehaviour, IClientGameUiBackend, IClientGameUiPrefabService, IClientGameUiWorldService
{
    private sealed class WorldLayerHandle : IClientGameUiWorldLayer
    {
        private ClientGameUiService service;
        public RectTransform Root { get; private set; }

        public WorldLayerHandle(ClientGameUiService service, RectTransform root)
        {
            this.service = service;
            Root = root;
        }

        public void Dispose()
        {
            if (service == null) return;
            if (Root != null) service.ReleaseWorldLayer(Root);
            Root = null;
            service = null;
        }
    }

    private sealed class ModalEntry
    {
        public int Id;
        public string LayerId;
        public RectTransform Layer;
        public GameObject View;
        public GameObject FocusTarget;
        public IDisposable InputBlocker;
    }

    private sealed class LayerHandle : IClientGameUiLayer
    {
        private ClientGameUiService service;
        private readonly string id;
        public IClientGameUiContainer Root { get; private set; }

        public LayerHandle(ClientGameUiService service, string id, RectTransform root)
        {
            this.service = service;
            this.id = id;
            Root = new UguiClientGameUiContainer(root);
        }

        public void Dispose()
        {
            if (service == null) return;
            service.ReleaseLayer(id);
            service = null;
            Root = null;
        }
    }

    private sealed class ModalHandle : IClientGameUiModal
    {
        private ClientGameUiService service;
        private readonly int id;
        public GameObject ViewRoot { get; private set; }

        public ModalHandle(ClientGameUiService service, int id, GameObject view)
        {
            this.service = service;
            this.id = id;
            ViewRoot = view;
        }

        public void Dispose()
        {
            if (service == null) return;
            service.CloseModal(id);
            service = null;
            ViewRoot = null;
        }
    }

    private sealed class CursorLease : IDisposable
    {
        private ClientGameUiService service;
        private readonly int id;
        public CursorLease(ClientGameUiService service, int id) { this.service = service; this.id = id; }
        public void Dispose()
        {
            if (service == null) return;
            service.ReleaseCursor(id);
            service = null;
        }
    }

    private sealed class CursorEntry
    {
        public int Id;
        public CursorLockMode Mode;
        public bool Visible;
    }

    private sealed class TextHandle : IClientGameUiText
    {
        private ClientGameUiService service;
        private GameObject textObject;
        private readonly TMP_Text label;

        public TextHandle(ClientGameUiService service, GameObject textObject, TMP_Text label)
        {
            this.service = service;
            this.textObject = textObject;
            this.label = label;
        }

        public string Text
        {
            get => label != null ? label.text : string.Empty;
            set { if (label != null) label.text = value ?? string.Empty; }
        }

        public void Dispose()
        {
            if (service == null) return;
            if (textObject != null) service.DestroyOwned(textObject);
            textObject = null;
            service = null;
        }
    }

    private sealed class PanelHandle : IClientGameUiPanel
    {
        private ClientGameUiService service;
        private GameObject panelObject;
        public PanelHandle(ClientGameUiService service, GameObject panelObject)
        {
            this.service = service;
            this.panelObject = panelObject;
        }
        public bool Visible
        {
            get => panelObject != null && panelObject.activeSelf;
            set { if (panelObject != null) panelObject.SetActive(value); }
        }
        public void Dispose()
        {
            if (service == null) return;
            if (panelObject != null) service.DestroyOwned(panelObject);
            panelObject = null;
            service = null;
        }
    }

    private sealed class ViewHandle : IClientGameUiView
    {
        private ClientGameUiService service;
        public GameObject Root { get; private set; }

        public ViewHandle(ClientGameUiService service, GameObject root)
        {
            this.service = service;
            Root = root;
        }

        public void SetVisible(bool visible)
        {
            if (Root != null) Root.SetActive(visible);
        }

        public void Dispose()
        {
            if (service == null) return;
            if (Root != null) service.DestroyOwned(Root);
            Root = null;
            service = null;
        }
    }

    private sealed class ButtonHandle : IUguiClientGameUiButton
    {
        private ClientGameUiService service;
        private GameObject root;
        private readonly Button button;
        private readonly TMP_Text label;
        private readonly Action callback;
        private readonly UnityEngine.Events.UnityAction clickAction;

        public Button NativeButton => button;

        public ButtonHandle(ClientGameUiService service, GameObject root, Button button,
            TMP_Text label, Action callback, UnityEngine.Events.UnityAction clickAction)
        {
            this.service = service;
            this.root = root;
            this.button = button;
            this.label = label;
            this.callback = callback;
            this.clickAction = clickAction;
        }

        public bool Interactable
        {
            get => button != null && button.interactable;
            set { if (button != null) button.interactable = value; }
        }

        public string Label
        {
            get => label != null ? label.text : string.Empty;
            set { if (label != null) label.text = value ?? string.Empty; }
        }

        public void Select()
        {
            if (button != null && button.interactable) button.Select();
        }

        public void Dispose()
        {
            if (service == null) return;
            if (button != null && callback != null) button.onClick.RemoveListener(clickAction);
            if (root != null) service.DestroyOwned(root);
            root = null;
            service = null;
        }
    }

    [SerializeField] private Vector2 referenceResolution = new Vector2(1920f, 1080f);
    [SerializeField] private CanvasScaler.ScreenMatchMode screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
    private readonly Dictionary<string, RectTransform> layers = new Dictionary<string, RectTransform>();
    private readonly HashSet<RectTransform> worldRoots = new HashSet<RectTransform>();
    private readonly List<ModalEntry> modals = new List<ModalEntry>();
    private readonly List<CursorEntry> cursorOverrides = new List<CursorEntry>();
    private RectTransform root;
    private Transform runtimeOwner;
    private IClientGameInputGate inputGate;
    private IClientGameUiInputContext inputService;
    private CursorLockMode previousCursorLock;
    private bool previousCursorVisible;
    private bool cursorStateCaptured;
    private CursorLockMode desiredCursorLock;
    private bool desiredCursorVisible;
    private GameObject previousSelectedControl;
    private bool focusStateCaptured;
    private ClientGameUiThemeDefinition theme;
    private int nextModalId;
    private int nextCursorId;

    public IClientGameUiContainer Root => root != null ? new UguiClientGameUiContainer(root) : null;

    public void Initialize(Transform owner, ClientGameUiThemeDefinition uiTheme = null)
    {
        if (root != null) return;
        InitializeWorld(owner);
        theme = uiTheme;
        desiredCursorLock = Cursor.lockState;
        desiredCursorVisible = Cursor.visible;
        var canvasObject = new GameObject("Client Game UI", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(owner, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(Mathf.Max(1f, referenceResolution.x),
            Mathf.Max(1f, referenceResolution.y));
        scaler.screenMatchMode = screenMatchMode;
        scaler.referencePixelsPerUnit = 100f;
        root = (RectTransform)canvasObject.transform;
        layers.Add("root", root);
    }

    public void InitializeWorld(Transform owner)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        if (runtimeOwner != null && runtimeOwner != owner)
            throw new InvalidOperationException("UI service is already bound to another runtime owner");
        runtimeOwner = owner;
    }

    void IClientGameUiBackend.Initialize(ClientGameUiBackendContext context)
    {
        Initialize(context.RuntimeOwner, context.Theme);
        BindInputGate(context.InputGate);
        BindInputService(context.Input);
    }

    public RectTransform CreateLayer(string id, int sortingOrder = 0)
    {
        if (root == null) throw new System.InvalidOperationException("Client game UI service is not initialized");
        if (string.IsNullOrWhiteSpace(id)) throw new System.ArgumentException("UI layer ID is required", nameof(id));
        if (layers.ContainsKey(id)) throw new System.InvalidOperationException("Duplicate client UI layer: " + id);
        var layerObject = new GameObject(id, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        RectTransform layer = (RectTransform)layerObject.transform;
        layer.SetParent(root, false);
        layer.anchorMin = Vector2.zero;
        layer.anchorMax = Vector2.one;
        layer.offsetMin = layer.offsetMax = Vector2.zero;
        Canvas canvas = layerObject.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = sortingOrder;
        layers.Add(id, layer);
        return layer;
    }

    public IClientGameUiLayer CreateLayerHandle(string id, int sortingOrder = 0)
    {
        RectTransform layer = CreateLayer(id, sortingOrder);
        return new LayerHandle(this, id, layer);
    }

    public IClientGameUiWorldLayer CreateWorldLayer(Transform parent, string id, float pixelsPerWorldUnit)
    {
        if (runtimeOwner == null) throw new InvalidOperationException("Client game UI service is not initialized");
        if (parent == null || (parent != runtimeOwner && !parent.IsChildOf(runtimeOwner)))
            throw new ArgumentException("World UI must belong to this game runtime", nameof(parent));
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("World UI ID is required", nameof(id));
        if (pixelsPerWorldUnit <= 0f) throw new ArgumentOutOfRangeException(nameof(pixelsPerWorldUnit));
        var value = new GameObject(id, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        RectTransform rect = (RectTransform)value.transform;
        rect.SetParent(parent, false);
        value.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        value.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = pixelsPerWorldUnit;
        worldRoots.Add(rect);
        return new WorldLayerHandle(this, rect);
    }

    private void ReleaseWorldLayer(RectTransform worldRoot)
    {
        worldRoots.Remove(worldRoot);
        if (worldRoot != null) DestroyOwned(worldRoot.gameObject);
    }

    public RectTransform EnsureOverlayCanvas(Transform parent, string id, int sortingOrder)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Overlay ID is required", nameof(id));
        if (root == null || (parent != root && !parent.IsChildOf(root)))
            throw new ArgumentException("Overlay must belong to this UI runtime", nameof(parent));
        Transform existing = parent.Find(id);
        if (existing != null)
        {
            if (existing is RectTransform rect && rect.GetComponent<Canvas>() != null) return rect;
            throw new InvalidOperationException("UI overlay name is already used: " + id);
        }
        var value = new GameObject(id, typeof(RectTransform), typeof(Canvas));
        RectTransform layer = (RectTransform)value.transform;
        layer.SetParent(parent, false);
        Canvas canvas = value.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = sortingOrder;
        return layer;
    }

    public IClientGameUiText CreateText(IClientGameUiContainer parentContainer, string id, string initialText,
        ClientGameUiTextOptions options)
    {
        RectTransform parent = RequireUguiParent(parentContainer);
        ValidateParent(parent, id);

        var textObject = new GameObject(id, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)textObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = options.AnchorMin;
        rect.anchorMax = options.AnchorMax;
        rect.pivot = options.Pivot;
        rect.anchoredPosition = options.AnchoredPosition;
        rect.sizeDelta = options.Size;
        TMP_Text label = textObject.GetComponent<TMP_Text>();
        label.text = initialText ?? string.Empty;
        label.fontSize = Mathf.Max(1f, options.UseThemeFontSize && theme != null
            ? theme.Resolve(options.FontRole, options.FontSize) : options.FontSize);
        label.color = options.UseThemeColor && theme != null
            ? theme.Resolve(options.ColorRole, options.Color) : options.Color;
        label.alignment = options.Alignment == ClientGameUiTextAlignment.Left
            ? TextAlignmentOptions.Left
            : options.Alignment == ClientGameUiTextAlignment.Right
                ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
        label.raycastTarget = options.RaycastTarget;
        return new TextHandle(this, textObject, label);
    }

    public IClientGameUiPanel CreatePanel(IClientGameUiContainer parentContainer, string id, ClientGameUiPanelOptions options)
    {
        RectTransform parent = RequireUguiParent(parentContainer);
        ValidateParent(parent, id);
        var panelObject = new GameObject(id, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)panelObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = options.AnchorMin;
        rect.anchorMax = options.AnchorMax;
        rect.pivot = options.Pivot;
        rect.anchoredPosition = options.AnchoredPosition;
        rect.sizeDelta = options.Size;
        Image image = panelObject.GetComponent<Image>();
        image.color = options.UseThemeColor && theme != null
            ? theme.Resolve(options.ColorRole, options.Color) : options.Color;
        image.raycastTarget = options.RaycastTarget;
        return new PanelHandle(this, panelObject);
    }

    public IClientGameUiView CreateView(IClientGameUiContainer parentContainer, string id, GameObject viewPrefab)
    {
        RectTransform parent = RequireUguiParent(parentContainer);
        ValidateParent(parent, id);
        if (viewPrefab == null) throw new ArgumentNullException(nameof(viewPrefab));
        GameObject view = Instantiate(viewPrefab, parent, false);
        view.name = id;
        return new ViewHandle(this, view);
    }

    public IClientGameUiButton CreateButton(IClientGameUiContainer parentContainer, string id, string label, Action onClick,
        ClientGameUiButtonOptions options)
    {
        RectTransform parent = RequireUguiParent(parentContainer);
        ValidateParent(parent, id);
        var buttonObject = new GameObject(id, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        RectTransform rect = (RectTransform)buttonObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = options.AnchorMin;
        rect.anchorMax = options.AnchorMax;
        rect.pivot = options.Pivot;
        rect.anchoredPosition = options.AnchoredPosition;
        rect.sizeDelta = options.Size;
        Image image = buttonObject.GetComponent<Image>();
        image.color = options.UseThemeColors && theme != null
            ? theme.Resolve(options.BackgroundRole, options.BackgroundColor) : options.BackgroundColor;
        Button button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;

        TMP_Text text = null;
        if (!options.OmitLabel)
        {
            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            RectTransform labelRect = (RectTransform)labelObject.transform;
            labelRect.SetParent(rect, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(8f, 4f);
            labelRect.offsetMax = new Vector2(-8f, -4f);
            text = labelObject.GetComponent<TMP_Text>();
            text.text = label ?? string.Empty;
            text.fontSize = Mathf.Max(1f, options.UseThemeFontSize && theme != null
                ? theme.Resolve(options.FontRole, options.FontSize) : options.FontSize);
            text.color = options.UseThemeColors && theme != null
                ? theme.Resolve(options.TextRole, options.TextColor) : options.TextColor;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
        }
        UnityEngine.Events.UnityAction clickAction = onClick != null ? new UnityEngine.Events.UnityAction(onClick) : null;
        if (clickAction != null) button.onClick.AddListener(clickAction);
        return new ButtonHandle(this, buttonObject, button, text, onClick, clickAction);
    }

    private void ValidateParent(RectTransform parent, string id)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("UI element ID is required", nameof(id));
        bool owned = root != null && (parent == root || parent.IsChildOf(root));
        if (!owned)
            foreach (RectTransform worldRoot in worldRoots)
                if (worldRoot != null && (parent == worldRoot || parent.IsChildOf(worldRoot)))
                {
                    owned = true;
                    break;
                }
        if (!owned)
            throw new ArgumentException("UI elements must belong to this game runtime", nameof(parent));
    }

    private static RectTransform RequireUguiParent(IClientGameUiContainer parent)
    {
        if (parent is IUguiClientGameUiContainer ugui && ugui.RectTransform != null)
            return ugui.RectTransform;
        throw new ArgumentException("This UI backend does not support the requested container", nameof(parent));
    }

    public IClientGameUiModal OpenModal(string id, GameObject viewPrefab, string owner = null)
    {
        if (viewPrefab == null) throw new ArgumentNullException(nameof(viewPrefab));
        if (root == null) throw new InvalidOperationException("Client game UI service is not initialized");
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Modal ID is required", nameof(id));

        int token = ++nextModalId;
        string layerId = $"modal:{id}:{token}";
        RectTransform layer = CreateLayer(layerId, 1000 + modals.Count);
        layer.gameObject.SetActive(false);
        GameObject view = null;
        ModalEntry entry = null;
        try
        {
            view = Instantiate(viewPrefab, layer, false);
            view.name = id;
            view.SetActive(false);
            if (modals.Count == 0)
            {
                previousSelectedControl = EventSystem.current != null
                    ? EventSystem.current.currentSelectedGameObject : null;
                focusStateCaptured = true;
                CaptureCursorState();
            }

            entry = new ModalEntry
            {
                Id = token,
                LayerId = layerId,
                Layer = layer,
                View = view,
                InputBlocker = inputService != null
                    ? inputService.AcquireModalContext(owner ?? id)
                    : EmptyDisposable.Instance
            };
            modals.Add(entry);
            layer.gameObject.SetActive(true);
            view.SetActive(true);
            Selectable[] selectableControls = view.GetComponentsInChildren<Selectable>(true);
            for (int i = 0; i < selectableControls.Length; i++)
                if (selectableControls[i].isActiveAndEnabled && selectableControls[i].interactable)
                {
                    entry.FocusTarget = selectableControls[i].gameObject;
                    break;
                }
            ApplyTopModalState();
            return new ModalHandle(this, token, view);
        }
        catch
        {
            if (entry != null)
            {
                modals.Remove(entry);
                entry.InputBlocker?.Dispose();
            }
            if (view != null) DestroyOwned(view);
            ReleaseLayer(layerId);
            ApplyTopModalState();
            throw;
        }
    }

    public void BindInputGate(IClientGameInputGate gate) => inputGate = gate;
    public void BindInputService(IClientGameUiInputContext service) => inputService = service;
    public void SetGameplayInputEnabled(bool enabled) => inputGate?.SetGameplayInputEnabled(enabled);
    public IDisposable AcquireGameplayInputBlocker(string owner)
        => inputService != null
            ? inputService.AcquireModalContext(owner)
            : EmptyDisposable.Instance;

    public void SetCursor(CursorLockMode mode, bool visible)
    {
        CaptureCursorState();
        desiredCursorLock = mode;
        desiredCursorVisible = visible;
        if (cursorOverrides.Count == 0)
        {
            Cursor.lockState = mode;
            Cursor.visible = visible;
        }
    }

    public IDisposable AcquireCursorState(CursorLockMode mode, bool visible)
    {
        CaptureCursorState();
        var entry = new CursorEntry { Id = ++nextCursorId, Mode = mode, Visible = visible };
        cursorOverrides.Add(entry);
        ApplyCursorState();
        return new CursorLease(this, entry.Id);
    }

    private void ReleaseCursor(int id)
    {
        int index = cursorOverrides.FindIndex(entry => entry.Id == id);
        if (index < 0) return;
        cursorOverrides.RemoveAt(index);
        ApplyCursorState();
    }

    private void ApplyCursorState()
    {
        if (cursorOverrides.Count > 0)
        {
            CursorEntry top = cursorOverrides[cursorOverrides.Count - 1];
            Cursor.lockState = top.Mode;
            Cursor.visible = top.Visible;
            return;
        }
        Cursor.lockState = desiredCursorLock;
        Cursor.visible = desiredCursorVisible;
    }

    public void Select(GameObject control)
    {
        if (EventSystem.current == null) return;
        EventSystem.current.SetSelectedGameObject(control);
    }

    public void ClearSelection() => Select(null);

    public void RestoreGlobalState()
    {
        while (modals.Count > 0) CloseModal(modals[modals.Count - 1].Id);
        cursorOverrides.Clear();
        if (cursorStateCaptured)
        {
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            cursorStateCaptured = false;
        }
        if (focusStateCaptured)
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(previousSelectedControl);
            previousSelectedControl = null;
            focusStateCaptured = false;
        }
    }

    private void CaptureCursorState()
    {
        if (cursorStateCaptured) return;
        previousCursorLock = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        cursorStateCaptured = true;
    }

    private void CloseModal(int id)
    {
        int index = modals.FindIndex(entry => entry.Id == id);
        if (index < 0) return;
        ModalEntry entry = modals[index];
        bool wasTop = index == modals.Count - 1;
        modals.RemoveAt(index);
        entry.InputBlocker?.Dispose();
        if (entry.View != null) DestroyOwned(entry.View);
        ReleaseLayer(entry.LayerId);
        if (wasTop) ApplyTopModalState();
    }

    private void ApplyTopModalState()
    {
        if (modals.Count == 0)
        {
            ApplyCursorState();
            if (focusStateCaptured && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(previousSelectedControl);
            previousSelectedControl = null;
            focusStateCaptured = false;
            return;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(modals[modals.Count - 1].FocusTarget);
    }

    private void ReleaseLayer(string id)
    {
        if (!layers.TryGetValue(id, out RectTransform layer)) return;
        layers.Remove(id);
        if (layer != null) DestroyOwned(layer.gameObject);
    }

    private void DestroyOwned(UnityEngine.Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }

    private void OnDestroy()
    {
        RestoreGlobalState();
        inputGate = null;
        inputService = null;
        layers.Clear();
        worldRoots.Clear();
        modals.Clear();
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new EmptyDisposable();
        public void Dispose() { }
    }
}

