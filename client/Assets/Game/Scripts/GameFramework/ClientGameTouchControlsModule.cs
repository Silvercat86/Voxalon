using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>Optional reusable touch layout for products that use character-like controls.</summary>
public sealed class ClientGameTouchControlsModule : ClientGameModuleBehaviour
{
    [SerializeField] private bool forceEnabled;
    [SerializeField] private string moveAction = "Gameplay/Move";
    [SerializeField] private string lookAction = "Gameplay/Look";
    [SerializeField] private string primaryAction = "Gameplay/Primary";
    [SerializeField] private string secondaryAction = "Gameplay/Secondary";
    [SerializeField] private string jumpAction = "Gameplay/Jump";
    [SerializeField] private string interactAction = "Gameplay/Interact";
    [SerializeField] private string pauseAction = "System/Pause";
    [SerializeField, Range(0f, .1f)] private float lookSensitivity = .02f;

    private IClientGameUiService ui;
    private IClientGameInputService input;
    private IClientGameUiLayer layer;
    private RectTransform safeAreaRoot;
    private Rect lastSafeArea;

    public override void Initialize(ClientGameModuleContext context)
    {
        ui = context.Require<IClientGameUiService>();
        input = context.Require<IClientGameInputService>();
    }

    public override void StartModule()
    {
        if (!forceEnabled && Touchscreen.current == null) return;
        layer = ui.CreateLayerHandle("TouchControls", 40);
        if (layer.Root is not IUguiClientGameUiContainer uguiLayer)
        {
            layer.Dispose();
            layer = null;
            Debug.LogWarning("The selected client UI backend does not provide the native surface required by touch controls", this);
            return;
        }
        var safeAreaObject = new GameObject("SafeArea", typeof(RectTransform));
        safeAreaRoot = (RectTransform)safeAreaObject.transform;
        safeAreaRoot.SetParent(uguiLayer.RectTransform, false);
        UpdateSafeArea();
        BuildLayout(safeAreaRoot);
    }

    public override void Tick(float deltaSeconds) => UpdateSafeArea();

    private void UpdateSafeArea()
    {
        if (safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
        Rect safe = Screen.safeArea;
        if (safe == lastSafeArea) return;
        lastSafeArea = safe;
        safeAreaRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        safeAreaRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        safeAreaRoot.offsetMin = safeAreaRoot.offsetMax = Vector2.zero;
    }

    private void BuildLayout(RectTransform root)
    {
        GameObject lookArea = CreateSurface(root, "LookArea", new Vector2(.42f, 0f),
            new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, .01f));
        lookArea.transform.SetAsFirstSibling();
        ClientGameVirtualLook look = lookArea.AddComponent<ClientGameVirtualLook>();
        look.SetActionPath(lookAction);
        look.SetSensitivity(lookSensitivity);
        look.BindInput(input);

        GameObject stick = CreateSurface(root, "MoveStick", Vector2.zero, Vector2.zero,
            new Vector2(70f, 70f), new Vector2(190f, 190f), new Color(.03f, .05f, .08f, .52f));
        Image stickImage = stick.GetComponent<Image>();
        stickImage.sprite = ClientGameUiShapeCache.Circle;
        stickImage.alphaHitTestMinimumThreshold = .1f;
        ClientGameVirtualStick virtualStick = stick.AddComponent<ClientGameVirtualStick>();
        virtualStick.SetActionPath(moveAction);
        virtualStick.BindInput(input);

        CreateButton(root, "Primary", primaryAction, new Vector2(1f, 0f),
            new Vector2(-230f, 80f), "ACT");
        CreateButton(root, "Secondary", secondaryAction, new Vector2(1f, 0f),
            new Vector2(-100f, 205f), "USE");
        CreateButton(root, "Jump", jumpAction, new Vector2(1f, 0f),
            new Vector2(-100f, 80f), "JUMP");
        CreateButton(root, "Interact", interactAction, new Vector2(1f, 0f),
            new Vector2(-100f, 330f), "INTERACT");
        CreateButton(root, "Pause", pauseAction, new Vector2(1f, 1f),
            new Vector2(-86f, -76f), "II");
    }

    private void CreateButton(RectTransform root, string id, string action, Vector2 anchor,
        Vector2 position, string label)
    {
        IClientGameUiButton handle = ui.CreateButton(new UguiClientGameUiContainer(root), id, label,
            null, new ClientGameUiButtonOptions
            {
                AnchorMin = anchor,
                AnchorMax = anchor,
                Pivot = new Vector2(.5f, .5f),
                AnchoredPosition = position,
                Size = new Vector2(112f, 112f),
                FontSize = 15f,
                BackgroundColor = new Color(.03f, .05f, .08f, .64f),
                TextColor = Color.white
            });
        Button button = ((IUguiClientGameUiButton)handle).NativeButton;
        GameObject buttonObject = button.gameObject;
        ClientGameVirtualButton control = buttonObject.AddComponent<ClientGameVirtualButton>();
        control.SetActionPath(action);
        control.BindInput(input);
    }

    private static GameObject CreateSurface(RectTransform parent, string id, Vector2 anchorMin,
        Vector2 anchorMax, Vector2 position, Vector2 size, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, id, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(anchorMin.x, anchorMin.y);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        Image image = value.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = true;
        return value;
    }

    public override void StopModule()
    {
        layer?.Dispose();
        layer = null;
        safeAreaRoot = null;
        ui = null;
        input = null;
    }
}
