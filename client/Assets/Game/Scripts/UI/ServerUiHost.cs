#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using UnityEngine;

public interface IServerUiView
{
    string WindowId { get; }
    bool IsOpen { get; }
    RectTransform WindowRect { get; }
    void Initialize(Transform parent, IServerUiSession session, IInventorySession inventory, ServerUiWindow window);
    void Apply(ServerUiWindow window);
    void Open();
    void Close();
}

/// <summary>Closed registry of client-supported templates. It contains no session state.</summary>
public static class ServerUiTemplateRegistry
{
    public static bool Supports(string template) =>
        string.Equals(template, "catalog_details", StringComparison.Ordinal) ||
        string.Equals(template, "primitive_canvas", StringComparison.Ordinal);

    public static IServerUiView Create(string template, GameObject owner)
    {
        if (owner == null || !Supports(template)) return null;
        return template == "primitive_canvas"
            ? (IServerUiView)owner.AddComponent<ServerPrimitiveView>()
            : owner.AddComponent<ServerCatalogView>();
    }
}

/// <summary>Owns the lifecycle of allow-listed server UI templates.</summary>
public sealed class ServerUiHost : MonoBehaviour
{
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    public event Action ActiveWindowRemoved;
    private IServerUiSession session;
    private IInventorySession inventory;
    private Transform parent;
    private Func<string, bool> navigate;
    private IServerUiView current;
    private ServerUiWindow currentDefinition;
    private long useCounter;
    private readonly Dictionary<string, long> lastUsed = new Dictionary<string, long>(StringComparer.Ordinal);
    private const int CachedViewLimit = 4;
    private readonly Dictionary<string, IServerUiView> views =
        new Dictionary<string, IServerUiView>(StringComparer.Ordinal);
    private readonly Dictionary<string, ServerUiWindow> viewDefinitions =
        new Dictionary<string, ServerUiWindow>(StringComparer.Ordinal);

    public bool IsOpen => current != null && current.IsOpen;
    public string CurrentWindowId => IsOpen ? current.WindowId : string.Empty;
    public RectTransform CurrentWindowRect => IsOpen ? current.WindowRect : null;
    public ServerUiWindow CurrentWindow
    {
        get
        {
            if (!IsOpen || session == null) return null;
            return session.TryGetServerUiWindow(current.WindowId, out ServerUiWindow value) ? value : null;
        }
    }

    public void Initialize(Transform viewParent, IServerUiSession uiSession, IInventorySession inventorySource,
        Func<string, bool> navigateToWindow)
    {
        if (session != null) return;
        parent = viewParent ?? throw new ArgumentNullException(nameof(viewParent));
        session = uiSession ?? throw new ArgumentNullException(nameof(uiSession));
        inventory = inventorySource ?? throw new ArgumentNullException(nameof(inventorySource));
        navigate = navigateToWindow ?? throw new ArgumentNullException(nameof(navigateToWindow));
        bindings.Bind(() => session.ServerUiChanged += OnServerUiChanged,
            () => session.ServerUiChanged -= OnServerUiChanged);
    }

    public bool HasWindow(string windowId) =>
        session != null && session.TryGetServerUiWindow(windowId, out ServerUiWindow window) &&
        ServerUiTemplateRegistry.Supports(window.Template);

    public bool Open(string windowId)
    {
        if (session == null || !session.TryGetServerUiWindow(windowId, out ServerUiWindow window) ||
            !ServerUiTemplateRegistry.Supports(window.Template)) return false;
        if (!views.TryGetValue(window.Id, out IServerUiView view))
        {
            view = Create(window);
            if (view == null) return false;
            views.Add(window.Id, view);
            viewDefinitions.Add(window.Id, window);
        }
        current?.Close();
        current = view;
        if (!ReferenceEquals(viewDefinitions[window.Id], window))
        {
            current.Apply(window);
            viewDefinitions[window.Id] = window;
        }
        currentDefinition = window;
        current.Open();
        lastUsed[window.Id] = ++useCounter;
        PruneCachedViews();
        return true;
    }

    public void Close()
    {
        current?.Close();
        current = null;
        currentDefinition = null;
    }

    private IServerUiView Create(ServerUiWindow window)
    {
        IServerUiView view = ServerUiTemplateRegistry.Create(window.Template, parent.gameObject);
        if (view == null) return null;
        if (view is ServerPrimitiveView primitive) primitive.SetNavigation(navigate);
        view.Initialize(parent, session, inventory, window);
        return view;
    }

    private void OnServerUiChanged()
    {
        if (current != null)
        {
            if (!session.TryGetServerUiWindow(current.WindowId, out ServerUiWindow window) ||
                !ServerUiTemplateRegistry.Supports(window.Template))
            {
                Close();
                ActiveWindowRemoved?.Invoke();
            }
            else if (!ReferenceEquals(currentDefinition, window))
            {
                current.Apply(window);
                currentDefinition = window;
                viewDefinitions[window.Id] = window;
            }
        }
        PruneCachedViews();
    }

    private void PruneCachedViews()
    {
        var removed = new List<string>();
        foreach (var pair in views)
            if (pair.Value != current && !session.TryGetServerUiWindow(pair.Key, out _))
                removed.Add(pair.Key);
        foreach (string id in removed) ReleaseView(id);
        while (views.Count > CachedViewLimit)
        {
            string oldestId = null;
            long oldestUse = long.MaxValue;
            foreach (var pair in views)
                if (pair.Value != current && lastUsed.TryGetValue(pair.Key, out long used) && used < oldestUse)
                { oldestId = pair.Key; oldestUse = used; }
            if (oldestId == null) break;
            ReleaseView(oldestId);
        }
    }

    private void ReleaseView(string id)
    {
        if (!views.TryGetValue(id, out IServerUiView view)) return;
        views.Remove(id);
        viewDefinitions.Remove(id);
        lastUsed.Remove(id);
        if (view.WindowRect != null) Destroy(view.WindowRect.gameObject);
        if (view is Component component) Destroy(component);
    }

    private void OnDestroy()
    {
        bindings.Dispose();
    }
}
#endif
