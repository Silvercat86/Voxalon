using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Touch controls selected from browser/device hints and actual gameplay input.</summary>
[DefaultExecutionOrder(-600)]
public sealed class MobileGameplayControls : MonoBehaviour
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern int VoxalonInputCapabilities();
    [DllImport("__Internal")]
    private static extern int VoxalonInputActivity();
#endif

    private PlayerInputReader input;
    private PlayerActionInput tapActions;
    private MobileController joystick;
    private MouseLook look;
    private GameObject controlsRoot;
    private IClientGameUiLayer controlsLayer;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private GameObject attackButton;
    private GameObject placeButton;
    private MobileLookPad lookPad;
    private bool touchMode;
    private bool detectedTouchMode;
    private EditorControlProfile editorProfile;
    private static Sprite joystickCircleSprite;
    private static Sprite swordIconSprite;
    private static Sprite pointingHandSprite;
    private static Sprite jumpIconSprite;
    private static readonly Vector2 AttackButtonPosition = new Vector2(-320f, 505f);
    private static readonly Vector2 PlaceButtonPosition = new Vector2(-490f, 320f);
    private static readonly Vector2 JumpButtonPosition = new Vector2(-255f, 295f);

    public static bool DetectInitialTouchMode()
    {
        int browserCapabilities = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
        browserCapabilities = VoxalonInputCapabilities();
#endif
        bool unityTouch = Input.touchSupported &&
            (Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer);
        return TouchControlMode.ShouldStartTouch(Application.isMobilePlatform, unityTouch,
            (browserCapabilities & 1) != 0, (browserCapabilities & 2) != 0,
            (browserCapabilities & 4) != 0);
    }

    public static bool UsesTouchControls()
    {
        MobileGameplayControls controls = FindAnyObjectByType<MobileGameplayControls>();
        if (controls != null && controls.input != null) return controls.touchMode;
        return TouchControlMode.ApplyEditorProfile(EditorControlProfileSettings.Current,
            DetectInitialTouchMode());
    }

    public void Initialize(Player player)
    {
        if (input != null) return;
        input = player != null ? player.InputReader : throw new ArgumentNullException(nameof(player));
        tapActions = player.GetComponent<PlayerActionInput>();
        look = player.GetComponent<MouseLook>();
        detectedTouchMode = DetectInitialTouchMode();
        editorProfile = EditorControlProfileSettings.Current;
        bindings.Bind(() => MobileControlSchemeSettings.Changed += ApplyControlScheme,
            () => MobileControlSchemeSettings.Changed -= ApplyControlScheme);
        if (TouchControlMode.ApplyEditorProfile(editorProfile, detectedTouchMode)) SetTouchMode(true);
    }

    private void Update()
    {
        if (input == null) return;
        bool touched = Input.touchCount > 0;
        bool keyboard = GameplayKeyPressed();
#if UNITY_WEBGL && !UNITY_EDITOR
        int browserActivity = VoxalonInputActivity();
        touched |= (browserActivity & 1) != 0;
        keyboard |= (browserActivity & 2) != 0;
#endif
        EditorControlProfile selectedProfile = EditorControlProfileSettings.Current;
        if (selectedProfile != editorProfile)
        {
            editorProfile = selectedProfile;
            bool selectedTouch = TouchControlMode.ApplyEditorProfile(editorProfile, detectedTouchMode);
            if (selectedTouch != touchMode) SetTouchMode(selectedTouch);
        }
        if (editorProfile != EditorControlProfile.Automatic) return;
        if (!input.GameplayEnabled) return;
        bool next = TouchControlMode.AfterInput(touchMode, touched, keyboard);
        if (next != touchMode) SetTouchMode(next);
    }

    private static bool GameplayKeyPressed() =>
        Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.S) ||
        Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.UpArrow) ||
        Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.LeftArrow) ||
        Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Space) ||
        Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift) ||
        Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Q);

    private void SetTouchMode(bool enabled)
    {
        touchMode = enabled;
        input.SetTouchControlsActive(enabled);
        if (enabled && controlsRoot == null) Build(look);
        if (enabled) ApplyControlScheme();
        if (!enabled) input.ClearMobileInput();
        if (controlsRoot != null) controlsRoot.SetActive(enabled);
        if (look != null)
        {
            look.device = enabled;
            look.LookAxis = Vector2.zero;
        }
        CursorLockController.SetTouchMode(enabled);
        MinecraftButtonFactory.SetTouchMode(enabled);
        if (!enabled && input.GameplayEnabled) CursorLockController.RequestGameplayLock();
    }

    private void Build(MouseLook look)
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(transform);
        controlsLayer = ui.CreateLayerHandle("RuntimeMobileControls", 50);
        GameObject canvasObject = ((IUguiClientGameUiContainer)controlsLayer.Root).RectTransform.gameObject;
        controlsRoot = canvasObject;

        GameObject stick = Circle(canvasObject.transform, "MoveStick", new Vector2(245f, 245f), new Vector2(155f, 155f));
        joystick = stick.AddComponent<MobileController>();
        GameObject knob = Circle(stick.transform, "Knob", new Vector2(105f, 105f), Vector2.zero);
        knob.GetComponent<RectTransform>().anchorMin = knob.GetComponent<RectTransform>().anchorMax = knob.GetComponent<RectTransform>().pivot = new Vector2(.5f, .5f);
        knob.GetComponent<Image>().raycastTarget = false;
        bindings.Bind(() => joystick.Changed += input.SetMobileMove,
            () => joystick.Changed -= input.SetMobileMove);

        GameObject lookPad = Panel(canvasObject.transform, "LookPad", new Color(1f, 1f, 1f, .01f));
        lookPad.transform.SetAsFirstSibling();
        RectTransform lookRect = (RectTransform)lookPad.transform;
        lookRect.anchorMin = new Vector2(.5f, 0f); lookRect.anchorMax = new Vector2(1f, 1f); lookRect.offsetMin = lookRect.offsetMax = Vector2.zero;
        this.lookPad = lookPad.AddComponent<MobileLookPad>(); this.lookPad.Initialize(look, input, tapActions);

        Button attack = CircularActionButton(canvasObject.transform, "BreakAttack",
            AttackButtonPosition, GetSwordIcon());
        attackButton = attack.gameObject;
        attack.gameObject.AddComponent<MobileHoldButton>().Initialize(input);
        JumpButton(canvasObject.transform, JumpButtonPosition, input);
        Button place = CircularActionButton(canvasObject.transform, "PlaceUse",
            PlaceButtonPosition, GetPointingHandIcon());
        placeButton = place.gameObject;
        place.onClick.AddListener(input.TriggerMobileSecondary);
    }

    private void ApplyControlScheme()
    {
        bool buttons = MobileControlSchemeSettings.Current == MobileControlScheme.Buttons;
        if (lookPad != null) lookPad.SetGestureMode(!buttons);
        if (attackButton != null) attackButton.SetActive(buttons);
        if (placeButton != null) placeButton.SetActive(buttons);
    }

    private static Button CircularActionButton(Transform parent, string name, Vector2 anchored, Sprite icon)
    {
        ClientGameUiService ui = parent.GetComponentInParent<ClientGameUiService>();
        if (ui == null) throw new InvalidOperationException("Mobile controls require a Game.UI layer");
        IClientGameUiButton handle = ui.CreateButton(new UguiClientGameUiContainer((RectTransform)parent),
            name, string.Empty, null, new ClientGameUiButtonOptions
            {
                OmitLabel = true,
                AnchorMin = new Vector2(1f, 0f),
                AnchorMax = new Vector2(1f, 0f),
                Pivot = new Vector2(1f, 0f),
                AnchoredPosition = anchored,
                Size = new Vector2(170f, 170f),
                BackgroundColor = new Color(0f, 0f, 0f, .42f)
            });
        Button button = ((IUguiClientGameUiButton)handle).NativeButton;
        RectTransform rect = (RectTransform)button.transform;
        Image surface = button.GetComponent<Image>();
        surface.sprite = GetJoystickCircleSprite();
        surface.alphaHitTestMinimumThreshold = .1f;
        if (icon == null) return button;

        var iconObject = ClientGameUiElementFactory.Create(rect, "Icon", typeof(CanvasRenderer), typeof(Image));
        RectTransform iconRect = (RectTransform)iconObject.transform;
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(.5f, .5f);
        iconRect.sizeDelta = new Vector2(96f, 96f);
        Image image = iconObject.GetComponent<Image>();
        image.sprite = icon;
        image.preserveAspect = true;
        image.raycastTarget = false;
        return button;
    }

    internal static Sprite GetSwordIcon()
    {
        if (swordIconSprite != null) return swordIconSprite;
        Texture2D texture = ItemIconResolver.Resolve(Items.IronSword) as Texture2D;
        if (texture == null) return null;
        swordIconSprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(.5f, .5f), texture.width, 0, SpriteMeshType.FullRect);
        return swordIconSprite;
    }

    internal static Sprite GetPointingHandIcon()
    {
        if (pointingHandSprite != null) return pointingHandSprite;
        const int size = 24;
        var hand = new bool[size * size];
        FillHand(hand, size, 8, 11, 11, 21);
        FillHand(hand, size, 9, 10, 22, 22);
        FillHand(hand, size, 12, 14, 10, 17);
        FillHand(hand, size, 13, 13, 18, 18);
        FillHand(hand, size, 15, 17, 9, 15);
        FillHand(hand, size, 16, 16, 16, 16);
        FillHand(hand, size, 18, 20, 8, 13);
        FillHand(hand, size, 19, 19, 14, 14);
        FillHand(hand, size, 8, 19, 5, 12);
        FillHand(hand, size, 3, 8, 9, 12);
        FillHand(hand, size, 4, 9, 8, 13);
        FillHand(hand, size, 6, 9, 7, 10);
        FillHand(hand, size, 9, 18, 2, 7);

        var pixels = new Color32[size * size];
        Color32 outline = new Color32(34, 32, 38, 255);
        Color32 highlight = new Color32(255, 232, 186, 255);
        Color32 fill = new Color32(239, 195, 145, 255);
        Color32 shadow = new Color32(193, 137, 103, 255);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int index = y * size + x;
            if (hand[index]) pixels[index] = y < 7 || x > 17 ? shadow : x < 12 && y > 12 ? highlight : fill;
            else if (TouchesHand(hand, size, x, y)) pixels[index] = outline;
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply();
        pointingHandSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(.5f, .5f), size, 0, SpriteMeshType.FullRect);
        return pointingHandSprite;
    }

    internal static Sprite GetJumpIcon()
    {
        if (jumpIconSprite != null) return jumpIconSprite;
        const int size = 24;
        var arrow = new bool[size * size];
        FillHand(arrow, size, 10, 13, 3, 13);
        FillHand(arrow, size, 5, 18, 13, 15);
        FillHand(arrow, size, 7, 16, 16, 18);
        FillHand(arrow, size, 9, 14, 19, 20);
        FillHand(arrow, size, 11, 12, 21, 21);

        var pixels = new Color32[size * size];
        Color32 outline = new Color32(34, 32, 38, 255);
        Color32 fill = new Color32(255, 240, 200, 255);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int index = y * size + x;
            if (arrow[index]) pixels[index] = fill;
            else if (TouchesHand(arrow, size, x, y)) pixels[index] = outline;
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply();
        jumpIconSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(.5f, .5f), size, 0, SpriteMeshType.FullRect);
        return jumpIconSprite;
    }

    private static void FillHand(bool[] pixels, int size, int left, int right, int bottom, int top)
    {
        for (int y = bottom; y <= top; y++)
        for (int x = left; x <= right; x++) pixels[y * size + x] = true;
    }

    private static bool TouchesHand(bool[] pixels, int size, int x, int y)
    {
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int nx = x + dx;
            int ny = y + dy;
            if (nx >= 0 && nx < size && ny >= 0 && ny < size && pixels[ny * size + nx]) return true;
        }
        return false;
    }

    private static void JumpButton(Transform parent, Vector2 anchored, PlayerInputReader input)
    {
        Button button = CircularActionButton(parent, "Jump", anchored, GetJumpIcon());
        MobileJumpButton jump = button.gameObject.AddComponent<MobileJumpButton>();
        jump.Initialize(input);
    }

    private static GameObject Circle(Transform parent, string name, Vector2 size, Vector2 anchored)
    {
        GameObject value = Panel(parent, name, new Color(0f, 0f, 0f, .42f));
        RectTransform rect = (RectTransform)value.transform; rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f); rect.anchoredPosition = anchored; rect.sizeDelta = size;
        Image image = value.GetComponent<Image>();
        image.sprite = GetJoystickCircleSprite();
        image.alphaHitTestMinimumThreshold = .1f;
        return value;
    }

    internal static Sprite GetJoystickCircleSprite()
    {
        if (joystickCircleSprite != null) return joystickCircleSprite;
        const int diameter = 64;
        var texture = new Texture2D(diameter, diameter, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[diameter * diameter];
        float center = (diameter - 1) * .5f;
        float radiusSquared = center * center;
        for (int y = 0; y < diameter; y++)
        for (int x = 0; x < diameter; x++)
        {
            float dx = x - center;
            float dy = y - center;
            pixels[y * diameter + x] = dx * dx + dy * dy <= radiusSquared
                ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        joystickCircleSprite = Sprite.Create(texture, new Rect(0f, 0f, diameter, diameter),
            new Vector2(.5f, .5f), diameter, 0, SpriteMeshType.FullRect);
        return joystickCircleSprite;
    }

    private static GameObject Panel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image)); value.GetComponent<Image>().color = color; return value;
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        controlsLayer?.Dispose();
        if (input != null) input.SetTouchControlsActive(false);
        if (touchMode) CursorLockController.SetTouchMode(false);
    }
}

public static class TouchControlMode
{
    public static bool ShouldStartTouch(bool unityMobile, bool unityTouch, bool coarsePointer,
        bool finePointer, bool browserTouch) =>
        unityMobile || coarsePointer || ((unityTouch || browserTouch) && !finePointer);

    public static bool AfterInput(bool current, bool touched, bool keyboard) =>
        touched || (current && !keyboard);

    public static bool ApplyEditorProfile(EditorControlProfile profile, bool detectedTouch) =>
        profile == EditorControlProfile.ForcedMobile ||
        (profile == EditorControlProfile.Automatic && detectedTouch);
}

public enum EditorControlProfile
{
    Automatic = 0,
    ForcedMobile = 1,
    ForcedDesktop = 2
}

public static class EditorControlProfileSettings
{
    public const string EditorPreferenceKey = "VOXALON.EditorControlProfile";

    public static EditorControlProfile Resolve(bool isEditor, int selected) =>
        isEditor && Enum.IsDefined(typeof(EditorControlProfile), selected)
            ? (EditorControlProfile)selected : EditorControlProfile.Automatic;

    public static EditorControlProfile Current
    {
        get
        {
#if UNITY_EDITOR
            return Resolve(true, UnityEditor.EditorPrefs.GetInt(EditorPreferenceKey));
#else
            return EditorControlProfile.Automatic;
#endif
        }
    }
}

public enum MobileControlScheme
{
    Gestures = 0,
    Buttons = 1
}

public static class MobileControlSchemeSettings
{
    public const string PreferenceKey = "VOXALON.MobileControlScheme";
    public static event Action Changed;

    public static MobileControlScheme Current => ClientCloudPlayerPrefs.GetInt(PreferenceKey, 0) == 1
        ? MobileControlScheme.Buttons : MobileControlScheme.Gestures;

    public static void Set(MobileControlScheme scheme)
    {
        if (Current == scheme) return;
        ClientCloudPlayerPrefs.SetInt(PreferenceKey, (int)scheme);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();
        Changed?.Invoke();
    }

    public static void NotifyRestored() => Changed?.Invoke();
}

public sealed class MobileHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    private const int NoPointer = int.MinValue;
    private PlayerInputReader input;
    private int pointerId = NoPointer;

    public void Initialize(PlayerInputReader source) => input = source;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (pointerId != NoPointer) return;
        pointerId = eventData.pointerId;
        input?.SetMobilePrimaryHeld(true);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (pointerId != eventData.pointerId) return;
        pointerId = NoPointer;
        input?.SetMobilePrimaryHeld(false);
    }

    private void OnDisable()
    {
        pointerId = NoPointer;
        input?.SetMobilePrimaryHeld(false);
    }
}

public readonly struct MobileGestureResult
{
    public readonly bool BeginPrimary;
    public readonly bool EndPrimary;
    public readonly bool TapAction;
    public readonly Vector2 LookDelta;

    public MobileGestureResult(bool beginPrimary = false, bool endPrimary = false,
        bool tapAction = false, Vector2 lookDelta = default)
    {
        BeginPrimary = beginPrimary;
        EndPrimary = endPrimary;
        TapAction = tapAction;
        LookDelta = lookDelta;
    }
}

public sealed class MobileLookGesture
{
    public const float HoldDelaySeconds = .28f;
    private enum Phase : byte { Idle, Pending, Holding, Looking }
    private Phase phase;
    private Vector2 startPosition;
    private Vector2 lastPosition;
    private float startTime;
    private float movementThresholdSquared;

    public bool IsActive => phase != Phase.Idle;

    public void Begin(Vector2 position, float time, float movementThreshold)
    {
        phase = Phase.Pending;
        startPosition = lastPosition = position;
        startTime = time;
        movementThresholdSquared = movementThreshold * movementThreshold;
    }

    public MobileGestureResult Move(Vector2 position)
    {
        if (phase == Phase.Idle) return default;
        Vector2 delta = position - lastPosition;
        lastPosition = position;
        if (phase != Phase.Looking && (position - startPosition).sqrMagnitude > movementThresholdSquared)
        {
            bool wasHolding = phase == Phase.Holding;
            phase = Phase.Looking;
            return new MobileGestureResult(endPrimary: wasHolding, lookDelta: position - startPosition);
        }
        return phase == Phase.Looking ? new MobileGestureResult(lookDelta: delta) : default;
    }

    public MobileGestureResult Tick(float time)
    {
        if (phase != Phase.Pending || time - startTime < HoldDelaySeconds) return default;
        phase = Phase.Holding;
        return new MobileGestureResult(beginPrimary: true);
    }

    public MobileGestureResult End(Vector2 position, float time)
    {
        MobileGestureResult moved = Move(position);
        bool tap = phase == Phase.Pending && time - startTime < HoldDelaySeconds;
        bool stop = phase == Phase.Holding || moved.EndPrimary;
        phase = Phase.Idle;
        return new MobileGestureResult(endPrimary: stop, tapAction: tap, lookDelta: moved.LookDelta);
    }

    public MobileGestureResult Cancel()
    {
        bool stop = phase == Phase.Holding;
        phase = Phase.Idle;
        return new MobileGestureResult(endPrimary: stop);
    }
}

[DefaultExecutionOrder(100)]
public sealed class MobileLookPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    private const int NoPointer = int.MinValue;
    private readonly MobileLookGesture gesture = new MobileLookGesture();
    private MouseLook look;
    private PlayerInputReader input;
    private PlayerActionInput tapActions;
    private int pointerId = NoPointer;
    private bool gestureMode = true;

    public void Initialize(MouseLook source, PlayerInputReader reader, PlayerActionInput actions)
    {
        look = source;
        input = reader;
        tapActions = actions;
    }

    public void SetGestureMode(bool enabled)
    {
        if (gestureMode == enabled) return;
        Apply(gesture.Cancel());
        pointerId = NoPointer;
        gestureMode = enabled;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (pointerId != NoPointer || input == null || !input.GameplayEnabled ||
            eventData.button != PointerEventData.InputButton.Left) return;
        pointerId = eventData.pointerId;
        if (gestureMode) gesture.Begin(eventData.position, Time.unscaledTime,
            Mathf.Max(18f, Screen.height * .025f));
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId != pointerId) return;
        if (gestureMode) Apply(gesture.Move(eventData.position));
        else if (look != null) look.LookAxis += eventData.delta * .02f;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId != pointerId) return;
        if (gestureMode) Apply(gesture.End(eventData.position, Time.unscaledTime));
        pointerId = NoPointer;
    }

    private void Update()
    {
        if (!gestureMode || !gesture.IsActive) return;
        if (input == null || !input.GameplayEnabled)
        {
            Apply(gesture.Cancel());
            pointerId = NoPointer;
            return;
        }
        Apply(gesture.Tick(Time.unscaledTime));
    }

    private void Apply(MobileGestureResult result)
    {
        if (result.EndPrimary) input?.SetMobilePrimaryHeld(false);
        if (result.BeginPrimary) input?.SetMobilePrimaryHeld(true);
        if (result.TapAction) tapActions?.HandleMobileTap();
        if (look != null) look.LookAxis += result.LookDelta * .02f;
    }

    private void OnDisable()
    {
        Apply(gesture.Cancel());
        pointerId = NoPointer;
        if (look != null) look.LookAxis = Vector2.zero;
    }
}

public sealed class MobileJumpButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    private PlayerInputReader input;
    public void Initialize(PlayerInputReader source) => input = source;
    public void OnPointerDown(PointerEventData eventData) => input?.SetMobileJumpHeld(true);
    public void OnPointerUp(PointerEventData eventData) => input?.SetMobileJumpHeld(false);
}
