using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;

public enum ClientGameInputContext
{
    Gameplay,
    Interface,
    Modal,
    Rebinding
}

/// <summary>Unity Input System profile selected by a client game product.</summary>
[CreateAssetMenu(menuName = "Game/Client Input Profile")]
public sealed class ClientGameInputProfile : ScriptableObject
{
    [SerializeField] private InputActionAsset actions;
    public InputActionAsset Actions => actions;
}

/// <summary>Action-based input shared by all game genres in this Unity client.</summary>
public interface IClientGameInputService
{
    bool GameplayEnabled { get; }
    bool HasTouchscreen { get; }
    Vector2 ReadVector2(string actionPath);
    bool HasVirtualInput(string actionPath);
    float ReadFloat(string actionPath);
    bool IsPressed(string actionPath);
    bool WasPressedThisFrame(string actionPath);
    bool WasReleasedThisFrame(string actionPath);
    string GetBindingDisplayString(string actionPath);
    void SetVirtualVector2(string actionPath, UnityEngine.Object source, Vector2 value);
    void AddVirtualDelta(string actionPath, UnityEngine.Object source, Vector2 delta);
    void SetVirtualButton(string actionPath, UnityEngine.Object source, bool pressed);
    void ClearVirtualInput(UnityEngine.Object source);
    string SaveBindingOverrides();
    void LoadBindingOverrides(string json);
    IDisposable BeginRebinding(string actionPath, int bindingIndex, Action<bool> completed);
    IDisposable PushContext(ClientGameInputContext context, string owner);
}

/// <summary>
/// Product-scoped action collection. A supplied InputActionAsset is cloned so runtime
/// enable state and binding overrides never mutate the shared profile asset.
/// </summary>
public sealed class ClientGameInputService : MonoBehaviour, IClientGameInputService, IClientGameInputGate, IClientGameUiInputContext
{
    public IDisposable AcquireModalContext(string owner) => PushContext(ClientGameInputContext.Modal, owner);

    private sealed class ContextEntry
    {
        public ClientGameInputContext Context;
        public string Owner;
    }

    private sealed class ContextLease : IDisposable
    {
        private ClientGameInputService service;
        private readonly int id;

        public ContextLease(ClientGameInputService service, int id)
        {
            this.service = service;
            this.id = id;
        }

        public void Dispose()
        {
            if (service == null) return;
            service.contexts.Remove(id);
            service = null;
        }
    }

    private readonly Dictionary<int, ContextEntry> contexts = new Dictionary<int, ContextEntry>();
    private readonly Dictionary<string, InputAction> actionCache = new Dictionary<string, InputAction>(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<int, Vector2>> virtualVectors = new Dictionary<string, Dictionary<int, Vector2>>(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<int, Vector2>> virtualDeltas = new Dictionary<string, Dictionary<int, Vector2>>(StringComparer.Ordinal);
    private readonly Dictionary<string, Vector2> virtualDeltaSamples = new Dictionary<string, Vector2>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> virtualDeltaSampleFrames = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> virtualButtons = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> virtualPressedFrames = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> virtualReleasedFrames = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> virtualPressedSamples = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> virtualReleasedSamples = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> virtualPressedSampleFrames = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> virtualReleasedSampleFrames = new Dictionary<string, int>(StringComparer.Ordinal);
    private InputActionAsset runtimeActions;
    private IClientGameSaveStore saveStore;
    private bool ownsRuntimeActions;
    private bool gameplayRequested = true;
    private bool initialized;
    private int nextContextId;

    public bool GameplayEnabled
    {
        get
        {
            if (!gameplayRequested) return false;
            foreach (ContextEntry entry in contexts.Values)
                if (entry.Context != ClientGameInputContext.Gameplay) return false;
            return true;
        }
    }
    public bool HasTouchscreen => Touchscreen.current != null;
    public bool GameplayInputEnabled => GameplayEnabled;

    public void Initialize(ClientGameInputProfile profile)
    {
        if (initialized) return;
        initialized = true;
        if (profile != null && profile.Actions != null)
        {
            runtimeActions = Instantiate(profile.Actions);
            runtimeActions.name = profile.Actions.name + " (Runtime)";
            ownsRuntimeActions = true;
        }
        else
        {
            runtimeActions = CreateDefaultActions();
            ownsRuntimeActions = true;
        }
        runtimeActions.Enable();
        if (saveStore != null && saveStore.HasKey("input.bindingOverrides"))
            LoadBindingOverrides(saveStore.GetString("input.bindingOverrides"));
    }

    public void BindSaveStore(IClientGameSaveStore store)
    {
        saveStore = store;
        if (initialized && saveStore != null && saveStore.HasKey("input.bindingOverrides"))
            LoadBindingOverrides(saveStore.GetString("input.bindingOverrides"));
    }

    public void SetGameplayInputEnabled(bool enabled)
    {
        gameplayRequested = enabled;
        if (!enabled) SuppressGameplayVirtualInput();
    }

    public void Shutdown()
    {
        if (initialized && saveStore != null && runtimeActions != null)
        {
            saveStore.SetString("input.bindingOverrides", SaveBindingOverrides());
            saveStore.Save();
        }
        contexts.Clear();
        virtualVectors.Clear();
        virtualDeltas.Clear();
        virtualDeltaSamples.Clear();
        virtualDeltaSampleFrames.Clear();
        virtualButtons.Clear();
        virtualPressedFrames.Clear();
        virtualReleasedFrames.Clear();
        virtualPressedSamples.Clear();
        virtualReleasedSamples.Clear();
        virtualPressedSampleFrames.Clear();
        virtualReleasedSampleFrames.Clear();
        runtimeActions?.Disable();
        gameplayRequested = false;
        initialized = false;
    }

    public Vector2 ReadVector2(string actionPath)
    {
        InputAction action = FindAction(actionPath);
        if (IsGameplayAction(actionPath) && !GameplayEnabled) return Vector2.zero;
        Vector2 value = action.ReadValue<Vector2>();
        if (virtualVectors.TryGetValue(actionPath, out Dictionary<int, Vector2> sources))
            foreach (Vector2 virtualValue in sources.Values) value += virtualValue;
        if (!virtualDeltaSampleFrames.TryGetValue(actionPath, out int sampleFrame) || sampleFrame != Time.frameCount)
        {
            Vector2 sample = Vector2.zero;
            if (virtualDeltas.TryGetValue(actionPath, out Dictionary<int, Vector2> pending))
            {
                foreach (Vector2 delta in pending.Values) sample += delta;
                virtualDeltas.Remove(actionPath);
            }
            virtualDeltaSamples[actionPath] = sample;
            virtualDeltaSampleFrames[actionPath] = Time.frameCount;
        }
        if (virtualDeltaSamples.TryGetValue(actionPath, out Vector2 virtualDelta)) value += virtualDelta;
        return value;
    }

    public bool HasVirtualInput(string actionPath)
    {
        if (string.IsNullOrWhiteSpace(actionPath)) return false;
        if (virtualVectors.TryGetValue(actionPath, out Dictionary<int, Vector2> vectors) && vectors.Count > 0) return true;
        if (virtualButtons.TryGetValue(actionPath, out HashSet<int> buttons) && buttons.Count > 0) return true;
        if (virtualDeltas.TryGetValue(actionPath, out Dictionary<int, Vector2> pending) && pending.Count > 0) return true;
        return virtualDeltaSampleFrames.TryGetValue(actionPath, out int frame) && frame == Time.frameCount &&
               virtualDeltaSamples.TryGetValue(actionPath, out Vector2 sample) && sample.sqrMagnitude > .000001f;
    }

    public float ReadFloat(string actionPath)
    {
        InputAction action = FindAction(actionPath);
        if (IsGameplayAction(actionPath) && !GameplayEnabled) return 0f;
        return action.ReadValue<float>();
    }

    public bool IsPressed(string actionPath)
    {
        InputAction action = FindAction(actionPath);
        return (!IsGameplayAction(actionPath) || GameplayEnabled) && (action.IsPressed() ||
            (virtualButtons.TryGetValue(actionPath, out HashSet<int> sources) && sources.Count > 0));
    }

    public bool WasPressedThisFrame(string actionPath)
    {
        InputAction action = FindAction(actionPath);
        if (IsGameplayAction(actionPath) && !GameplayEnabled)
        {
            virtualPressedFrames.Remove(actionPath);
            return false;
        }
        return action.WasPressedThisFrame() || SampleVirtualEdge(actionPath, virtualPressedFrames,
            virtualPressedSamples, virtualPressedSampleFrames);
    }

    public bool WasReleasedThisFrame(string actionPath)
    {
        InputAction action = FindAction(actionPath);
        if (IsGameplayAction(actionPath) && !GameplayEnabled)
        {
            virtualReleasedFrames.Remove(actionPath);
            return false;
        }
        return action.WasReleasedThisFrame() || SampleVirtualEdge(actionPath, virtualReleasedFrames,
            virtualReleasedSamples, virtualReleasedSampleFrames);
    }

    public string GetBindingDisplayString(string actionPath)
        => FindAction(actionPath).GetBindingDisplayString();

    public void SetVirtualVector2(string actionPath, UnityEngine.Object source, Vector2 value)
    {
        FindAction(actionPath);
        int sourceId = SourceId(source);
        if (!virtualVectors.TryGetValue(actionPath, out Dictionary<int, Vector2> sources))
            virtualVectors.Add(actionPath, sources = new Dictionary<int, Vector2>());
        if (value.sqrMagnitude < .000001f) sources.Remove(sourceId);
        else sources[sourceId] = value;
        if (sources.Count == 0) virtualVectors.Remove(actionPath);
    }

    public void AddVirtualDelta(string actionPath, UnityEngine.Object source, Vector2 delta)
    {
        FindAction(actionPath);
        if (delta.sqrMagnitude < .000001f) return;
        int sourceId = SourceId(source);
        if (!virtualDeltas.TryGetValue(actionPath, out Dictionary<int, Vector2> sources))
            virtualDeltas.Add(actionPath, sources = new Dictionary<int, Vector2>());
        sources[sourceId] = sources.TryGetValue(sourceId, out Vector2 previous) ? previous + delta : delta;
    }

    public void SetVirtualButton(string actionPath, UnityEngine.Object source, bool pressed)
    {
        FindAction(actionPath);
        int sourceId = SourceId(source);
        if (!virtualButtons.TryGetValue(actionPath, out HashSet<int> sources))
            virtualButtons.Add(actionPath, sources = new HashSet<int>());
        bool wasPressed = sources.Count > 0;
        if (pressed) sources.Add(sourceId);
        else sources.Remove(sourceId);
        bool isPressed = sources.Count > 0;
        if (!wasPressed && isPressed) virtualPressedFrames[actionPath] = Time.frameCount;
        if (wasPressed && !isPressed) virtualReleasedFrames[actionPath] = Time.frameCount;
        if (!isPressed) virtualButtons.Remove(actionPath);
    }

    public void ClearVirtualInput(UnityEngine.Object source)
    {
        if (ReferenceEquals(source, null)) return;
        int sourceId = SourceId(source);
        ClearVirtualValues(virtualVectors, sourceId);
        ClearVirtualValues(virtualDeltas, sourceId);
        var released = new List<string>();
        foreach (KeyValuePair<string, HashSet<int>> entry in virtualButtons)
        {
            bool wasPressed = entry.Value.Count > 0;
            entry.Value.Remove(sourceId);
            if (wasPressed && entry.Value.Count == 0) released.Add(entry.Key);
        }
        for (int i = 0; i < released.Count; i++)
        {
            virtualButtons.Remove(released[i]);
            virtualReleasedFrames[released[i]] = Time.frameCount;
        }
    }

    public string SaveBindingOverrides() => runtimeActions.SaveBindingOverridesAsJson();

    public void LoadBindingOverrides(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        runtimeActions.LoadBindingOverridesFromJson(json);
        actionCache.Clear();
    }

    public IDisposable BeginRebinding(string actionPath, int bindingIndex, Action<bool> completed)
    {
        InputAction action = FindAction(actionPath);
        if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            throw new ArgumentOutOfRangeException(nameof(bindingIndex));
        IDisposable context = PushContext(ClientGameInputContext.Rebinding, "Rebinding " + actionPath);
        InputActionRebindingExtensions.RebindingOperation operation = null;
        bool finished = false;
        operation = action.PerformInteractiveRebinding(bindingIndex)
            .OnComplete(_ => Finish(true))
            .OnCancel(_ => Finish(false));
        operation.Start();
        return new RebindingHandle(() => Finish(false));

        void Finish(bool success)
        {
            if (finished) return;
            finished = true;
            try { completed?.Invoke(success); }
            finally
            {
                operation?.Dispose();
                context.Dispose();
            }
        }
    }

    public IDisposable PushContext(ClientGameInputContext context, string owner)
    {
        int id = ++nextContextId;
        contexts.Add(id, new ContextEntry
        {
            Context = context,
            Owner = string.IsNullOrWhiteSpace(owner) ? context.ToString() : owner.Trim()
        });
        if (context != ClientGameInputContext.Gameplay) SuppressGameplayVirtualInput();
        return new ContextLease(this, id);
    }

    private static int SourceId(UnityEngine.Object source)
    {
        if (ReferenceEquals(source, null) || source == null) throw new ArgumentNullException(nameof(source));
        return RuntimeHelpers.GetHashCode(source);
    }

    private static bool SampleVirtualEdge(string actionPath, Dictionary<string, int> pending,
        Dictionary<string, bool> samples, Dictionary<string, int> sampleFrames)
    {
        if (sampleFrames.TryGetValue(actionPath, out int currentSampleFrame) &&
            currentSampleFrame == Time.frameCount && samples.TryGetValue(actionPath, out bool cached))
            return cached;

        bool pressed = false;
        if (pending.TryGetValue(actionPath, out int eventFrame))
        {
            pressed = eventFrame >= Time.frameCount - 1 && eventFrame <= Time.frameCount;
            if (eventFrame <= Time.frameCount) pending.Remove(actionPath);
        }
        samples[actionPath] = pressed;
        sampleFrames[actionPath] = Time.frameCount;
        return pressed;
    }

    private static void ClearVirtualValues(Dictionary<string, Dictionary<int, Vector2>> values, int sourceId)
    {
        var empty = new List<string>();
        foreach (KeyValuePair<string, Dictionary<int, Vector2>> entry in values)
        {
            entry.Value.Remove(sourceId);
            if (entry.Value.Count == 0) empty.Add(entry.Key);
        }
        for (int i = 0; i < empty.Count; i++) values.Remove(empty[i]);
    }

    private void SuppressGameplayVirtualInput()
    {
        var removedButtons = new List<string>();
        foreach (KeyValuePair<string, HashSet<int>> entry in virtualButtons)
        {
            if (!IsGameplayAction(entry.Key)) continue;
            if (entry.Value.Count > 0) virtualReleasedFrames[entry.Key] = Time.frameCount;
            removedButtons.Add(entry.Key);
        }
        for (int i = 0; i < removedButtons.Count; i++) virtualButtons.Remove(removedButtons[i]);
        RemoveGameplayVirtualValues(virtualVectors);
        RemoveGameplayVirtualValues(virtualDeltas);
        RemoveGameplayEntries(virtualPressedFrames);
        RemoveGameplayEntries(virtualReleasedFrames);
        RemoveGameplayEntries(virtualPressedSamples);
        RemoveGameplayEntries(virtualReleasedSamples);
        RemoveGameplayEntries(virtualPressedSampleFrames);
        RemoveGameplayEntries(virtualReleasedSampleFrames);
    }

    private static void RemoveGameplayVirtualValues(Dictionary<string, Dictionary<int, Vector2>> values)
    {
        var removed = new List<string>();
        foreach (string actionPath in values.Keys)
            if (IsGameplayAction(actionPath)) removed.Add(actionPath);
        for (int i = 0; i < removed.Count; i++) values.Remove(removed[i]);
    }

    private static void RemoveGameplayEntries<T>(Dictionary<string, T> values)
    {
        var removed = new List<string>();
        foreach (string actionPath in values.Keys)
            if (IsGameplayAction(actionPath)) removed.Add(actionPath);
        for (int i = 0; i < removed.Count; i++) values.Remove(removed[i]);
    }

    private sealed class RebindingHandle : IDisposable
    {
        private Action cancel;
        public RebindingHandle(Action cancel) => this.cancel = cancel;
        public void Dispose()
        {
            Action value = cancel;
            cancel = null;
            value?.Invoke();
        }
    }

    private InputAction FindAction(string actionPath)
    {
        if (runtimeActions == null) throw new InvalidOperationException("Client game input service is not initialized");
        if (string.IsNullOrWhiteSpace(actionPath)) throw new ArgumentException("Input action path is required", nameof(actionPath));
        if (actionCache.TryGetValue(actionPath, out InputAction cached)) return cached;
        InputAction action = runtimeActions.FindAction(actionPath, false);
        if (action == null) throw new KeyNotFoundException($"Input action '{actionPath}' is missing from profile '{runtimeActions.name}'");
        actionCache.Add(actionPath, action);
        return action;
    }

    private static bool IsGameplayAction(string actionPath)
        => actionPath.StartsWith("Gameplay/", StringComparison.OrdinalIgnoreCase);

    private void OnDestroy()
    {
        Shutdown();
        actionCache.Clear();
        if (runtimeActions == null) return;
        if (ownsRuntimeActions)
        {
            if (Application.isPlaying) Destroy(runtimeActions);
            else DestroyImmediate(runtimeActions);
        }
        runtimeActions = null;
    }

    private static InputActionAsset CreateDefaultActions()
    {
        var asset = ScriptableObject.CreateInstance<InputActionAsset>();
        asset.name = "Default Client Game Actions";
        InputActionMap gameplay = asset.AddActionMap("Gameplay");
        InputAction move = gameplay.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
        move.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        move.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
        move.AddBinding("<Gamepad>/leftStick");

        InputAction look = gameplay.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
        look.AddBinding("<Mouse>/delta");
        look.AddBinding("<Gamepad>/rightStick");

        AddButton(gameplay, "Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
        AddButton(gameplay, "Sprint", "<Keyboard>/leftShift", "<Gamepad>/leftStickPress");
        AddButton(gameplay, "Interact", "<Keyboard>/e", "<Gamepad>/buttonWest");
        AddButton(gameplay, "Primary", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
        AddButton(gameplay, "Secondary", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
        AddButton(gameplay, "Select", "<Mouse>/leftButton", "<Gamepad>/buttonSouth");
        AddButton(gameplay, "Alternate", "<Mouse>/rightButton", "<Gamepad>/buttonEast");

        InputActionMap ui = asset.AddActionMap("UI");
        InputAction navigate = ui.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2");
        navigate.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
        navigate.AddBinding("<Gamepad>/dpad");
        navigate.AddBinding("<Gamepad>/leftStick");
        AddButton(ui, "Submit", "<Keyboard>/enter", "<Gamepad>/buttonSouth");
        AddButton(ui, "Cancel", "<Keyboard>/escape", "<Gamepad>/buttonEast");
        ui.AddAction("Point", InputActionType.PassThrough, expectedControlLayout: "Vector2").AddBinding("<Pointer>/position");
        ui.AddAction("Scroll", InputActionType.PassThrough, expectedControlLayout: "Vector2").AddBinding("<Mouse>/scroll");

        InputActionMap system = asset.AddActionMap("System");
        AddButton(system, "Pause", "<Keyboard>/escape", "<Gamepad>/start");
        AddButton(system, "Back", "<Keyboard>/escape", "<Gamepad>/buttonEast");
        return asset;
    }

    private static void AddButton(InputActionMap map, string name, string keyboardOrMouse, string gamepad)
    {
        InputAction action = map.AddAction(name, InputActionType.Button);
        action.AddBinding(keyboardOrMouse);
        action.AddBinding(gamepad);
    }
}
