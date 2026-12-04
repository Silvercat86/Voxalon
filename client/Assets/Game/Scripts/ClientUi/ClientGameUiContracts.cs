using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public interface IClientGameInputGate
{
    bool GameplayInputEnabled { get; }
    void SetGameplayInputEnabled(bool enabled);
}

public interface IClientGameUiInputContext
{
    IDisposable AcquireModalContext(string owner);
}

public interface IClientGameUiService
{
    IClientGameUiContainer Root { get; }
    IClientGameUiLayer CreateLayerHandle(string id, int sortingOrder = 0);
    IClientGameUiPanel CreatePanel(IClientGameUiContainer parent, string id, ClientGameUiPanelOptions options);
    IClientGameUiText CreateText(IClientGameUiContainer parent, string id, string initialText,
        ClientGameUiTextOptions options);
    IClientGameUiButton CreateButton(IClientGameUiContainer parent, string id, string label, Action onClick,
        ClientGameUiButtonOptions options);
    IClientGameUiPrimitive CreatePrimitive(IClientGameUiContainer parent, ClientGameUiPrimitiveOptions options);
    GameObject CreateNativeElement(Transform parent, string id, params Type[] components);
    void SetGameplayInputEnabled(bool enabled);
    IDisposable AcquireGameplayInputBlocker(string owner);
    IDisposable AcquireCursorState(CursorLockMode mode, bool visible);
    void SetCursor(CursorLockMode mode, bool visible);
    void Select(GameObject control);
    void ClearSelection();
}

public readonly struct ClientGameUiBackendContext
{
    public readonly Transform RuntimeOwner;
    public readonly IClientGameUiInputContext Input;
    public readonly IClientGameInputGate InputGate;
    public readonly ClientGameUiThemeDefinition Theme;
    public ClientGameUiBackendContext(Transform runtimeOwner, IClientGameUiInputContext input,
        IClientGameInputGate inputGate, ClientGameUiThemeDefinition theme)
    {
        RuntimeOwner = runtimeOwner;
        Input = input;
        InputGate = inputGate;
        Theme = theme;
    }
}

/// <summary>Pluggable renderer/input adapter selected from the game runtime composition.</summary>
public interface IClientGameUiBackend : IClientGameUiService
{
    void Initialize(ClientGameUiBackendContext context);
    void RestoreGlobalState();
}

/// <summary>Opaque parent handle. Product UI code can build screens without depending on uGUI.</summary>
public interface IClientGameUiContainer { }

/// <summary>Optional native uGUI escape hatch for custom controls such as virtual joysticks.</summary>
public interface IUguiClientGameUiContainer : IClientGameUiContainer
{
    RectTransform RectTransform { get; }
}

/// <summary>Prefab-backed views are Unity/uGUI-specific and kept outside the portable UI contract.</summary>
public interface IClientGameUiPrefabService
{
    IClientGameUiView CreateView(IClientGameUiContainer parent, string id, GameObject viewPrefab);
    IClientGameUiModal OpenModal(string id, GameObject viewPrefab, string owner = null);
}

public interface IClientGameUiWorldLayer : IDisposable
{
    RectTransform Root { get; }
}

public interface IClientGameUiWorldService
{
    void InitializeWorld(Transform owner);
    IClientGameUiWorldLayer CreateWorldLayer(Transform parent, string id, float pixelsPerWorldUnit);
}

public readonly struct ClientGameScreenChange
{
    public readonly string Previous;
    public readonly string Current;
    public readonly bool IsBackNavigation;
    public ClientGameScreenChange(string previous, string current, bool isBackNavigation)
    {
        Previous = previous;
        Current = current;
        IsBackNavigation = isBackNavigation;
    }
}

/// <summary>Backend-neutral navigation state for a product's non-modal screens.</summary>
public interface IClientGameUiNavigationService
{
    string CurrentScreen { get; }
    IReadOnlyList<string> History { get; }
    event Action<ClientGameScreenChange> ScreenChanged;
    bool NavigateTo(string screenId);
    bool NavigateBack();
    void Reset(string screenId = null);
}

public sealed class ClientGameUiNavigationService : IClientGameUiNavigationService
{
    private readonly List<string> history = new List<string>();
    public string CurrentScreen => history.Count == 0 ? null : history[history.Count - 1];
    public IReadOnlyList<string> History => history.AsReadOnly();
    public event Action<ClientGameScreenChange> ScreenChanged;

    public bool NavigateTo(string screenId)
    {
        if (string.IsNullOrWhiteSpace(screenId)) throw new ArgumentException("Screen ID is required", nameof(screenId));
        screenId = screenId.Trim();
        if (string.Equals(CurrentScreen, screenId, StringComparison.Ordinal)) return false;
        string previous = CurrentScreen;
        history.Add(screenId);
        NotifyScreenChanged(new ClientGameScreenChange(previous, CurrentScreen, false));
        return true;
    }

    public bool NavigateBack()
    {
        if (history.Count < 2) return false;
        string previous = CurrentScreen;
        history.RemoveAt(history.Count - 1);
        NotifyScreenChanged(new ClientGameScreenChange(previous, CurrentScreen, true));
        return true;
    }

    public void Reset(string screenId = null)
    {
        string previous = CurrentScreen;
        history.Clear();
        if (!string.IsNullOrWhiteSpace(screenId)) history.Add(screenId.Trim());
        if (!string.Equals(previous, CurrentScreen, StringComparison.Ordinal))
            NotifyScreenChanged(new ClientGameScreenChange(previous, CurrentScreen, false));
    }

    private void NotifyScreenChanged(ClientGameScreenChange change)
    {
        Action<ClientGameScreenChange> listeners = ScreenChanged;
        if (listeners == null) return;
        foreach (Action<ClientGameScreenChange> listener in listeners.GetInvocationList())
        {
            try { listener(change); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}

public sealed class UguiClientGameUiContainer : IUguiClientGameUiContainer
{
    public RectTransform RectTransform { get; }
    public UguiClientGameUiContainer(RectTransform rectTransform) => RectTransform = rectTransform;
}

public enum ClientGameUiTextAlignment { Left, Center, Right }

public struct ClientGameUiTextOptions
{
    public Vector2 AnchorMin;
    public Vector2 AnchorMax;
    public Vector2 Pivot;
    public Vector2 AnchoredPosition;
    public Vector2 Size;
    public float FontSize;
    public Color Color;
    public ClientGameUiTextAlignment Alignment;
    public bool RaycastTarget;
    public bool UseThemeColor;
    public ClientGameUiColorRole ColorRole;
    public bool UseThemeFontSize;
    public ClientGameUiFontRole FontRole;
}

public struct ClientGameUiPanelOptions
{
    public Vector2 AnchorMin;
    public Vector2 AnchorMax;
    public Vector2 Pivot;
    public Vector2 AnchoredPosition;
    public Vector2 Size;
    public Color Color;
    public bool RaycastTarget;
    public bool UseThemeColor;
    public ClientGameUiColorRole ColorRole;
}

public struct ClientGameUiButtonOptions
{
    public bool OmitLabel;
    public Vector2 AnchorMin;
    public Vector2 AnchorMax;
    public Vector2 Pivot;
    public Vector2 AnchoredPosition;
    public Vector2 Size;
    public float FontSize;
    public Color BackgroundColor;
    public Color TextColor;
    public bool UseThemeColors;
    public ClientGameUiColorRole BackgroundRole;
    public ClientGameUiColorRole TextRole;
    public bool UseThemeFontSize;
    public ClientGameUiFontRole FontRole;
}

public interface IClientGameUiText : IDisposable
{
    string Text { get; set; }
}

public interface IClientGameUiPanel : IDisposable
{
    bool Visible { get; set; }
}

public interface IClientGameUiLayer : IDisposable
{
    IClientGameUiContainer Root { get; }
}

public interface IClientGameUiView : IDisposable
{
    GameObject Root { get; }
    void SetVisible(bool visible);
}

public interface IClientGameUiButton : IDisposable
{
    bool Interactable { get; set; }
    string Label { get; set; }
    void Select();
}

public interface IUguiClientGameUiButton : IClientGameUiButton
{
    Button NativeButton { get; }
}

public interface IClientGameUiModal : IDisposable
{
    GameObject ViewRoot { get; }
}

/// <summary>Game independent visual and interaction element. Values and actions are supplied by the host game.</summary>
public interface IClientGameUiPrimitive : IDisposable
{
    string Id { get; }
    string Kind { get; }
    GameObject Root { get; }
    IClientGameUiContainer Container { get; }
    void SetVisible(bool visible);
    void SetValue(float value);
    void SetText(string value);
    void SetEnabled(bool enabled);
}

public sealed class ClientGameUiPrimitiveOptions
{
    public string Id, Kind, Text, Placeholder, Tooltip, Asset, FillDirection;
    public string[] Options = Array.Empty<string>();
    public Vector2 Position, Size;
    public Color Color = Color.white, Background = new Color(.1f,.12f,.15f,1f), Accent = new Color(.3f,.7f,1f,1f);
    public float FontSize = 24f, Value, Minimum, Maximum = 1f, Step = 1f, Spacing = 4f, Padding = 4f;
    public int Columns = 1, MaxLength = 128, SelectedIndex;
    public bool Enabled = true, Visible = true, Horizontal, WholeNumbers;
    public Sprite Sprite, FilledSprite, EmptySprite, HalfSprite;
    public Func<string> ReadText;
    public Action<Action> SubscribeText;
    public Action<Action> UnsubscribeText;
    public Func<float> ReadValue;
    public Action<Action> SubscribeValue;
    public Action<Action> UnsubscribeValue;
    public Action Clicked;
    public Action<string> Submitted, Changed;
    public Action<float> ValueChanged;
    public Func<object> DragPayload;
    public Action<object> Dropped;
}

