#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Application screen for selecting an endpoint supplied by the server directory.</summary>
public sealed class ServerBrowserView : MonoBehaviour, IAppScreen, IServerBrowserPresentation
{
    public string ScreenId => "server-browser";
    public GameObject Root => root;

    private GameObject root;
    private GameObject legacyPanel;
    private TMP_Text version;
    private TMP_Text status;
    private RectTransform content;
    private Button retryButton;
    private Button mainMenuButton;
    private string lastVersion;
    private string lastError;
    private IReadOnlyList<ServerDirectoryEntry> lastServers;
    private Action<ServerDirectoryEntry> lastSelectServer;
    private Action lastRetry;
    private ServerPrimitiveView primitiveView;
    private ServerSelectorActionSession primitiveSession;
    private IReadOnlyList<ServerDirectoryEntry> uiServers;
    private IServerDirectorySource uiDirectory;
    private ServerUiWindow uiWindow;
    private string uiState;
    private Action<ServerDirectoryEntry> uiSelectServer;
    private Action uiBackToMenu;
    private CancellationTokenSource uiRefreshCancellation;
    private int uiRefreshGeneration;
    private bool uiRefreshRunning;
    private float nextUiRefreshAt;
    private int displayMode;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private const float UiRefreshIntervalSeconds = 15f;

    public void Initialize(AppScreenHost host, Action showMainMenu = null)
    {
        if (root != null) return;
        if (host == null) throw new ArgumentNullException(nameof(host));
        Build(host.SystemLayer, showMainMenu);
        bindings.Bind(() => GameLocalization.Changed += RefreshLanguage,
            () => GameLocalization.Changed -= RefreshLanguage);
        host.Register(this);
    }

    public void ShowLoading(string clientVersion)
    {
        ShowLegacyPanel();
        lastVersion = clientVersion;
        displayMode = 1;
        version.text = GameLocalization.Text("Версия клиента: ") + clientVersion;
        status.text = GameLocalization.Text("Получаем актуальный список серверов…");
        retryButton.gameObject.SetActive(false);
        CenterMainMenuButton();
        ClearEntries();
    }

    public void ShowServers(string clientVersion, IReadOnlyList<ServerDirectoryEntry> servers,
        Action<ServerDirectoryEntry> selectServer)
    {
        ShowLegacyPanel();
        lastVersion = clientVersion;
        lastServers = servers;
        lastSelectServer = selectServer;
        displayMode = 2;
        version.text = GameLocalization.Text("Версия клиента: ") + clientVersion;
        status.text = servers.Count == 0 ? GameLocalization.Text("Для этой версии пока нет доступных серверов") :
            GameLocalization.Text("Выберите сервер");
        retryButton.gameObject.SetActive(false);
        CenterMainMenuButton();
        ClearEntries();
        foreach (ServerDirectoryEntry entry in servers)
        {
            ServerDirectoryEntry selected = entry;
            string label = string.IsNullOrWhiteSpace(entry.Description)
                ? entry.Name
                : entry.Name + "\n" + entry.Description;
            Button button = MinecraftButtonFactory.Create(content, "Server_" + entry.Id,
                () => selectServer?.Invoke(selected), label, null, new Vector2(650f, 92f));
            LayoutElement layout = button.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = 92f;
            layout.flexibleWidth = 1f;
        }
    }

    public void ShowServerUi(string clientVersion, ServerUiWindow window, string state,
        IReadOnlyList<ServerDirectoryEntry> servers, IServerDirectorySource directory,
        Action<ServerDirectoryEntry> selectServer, Action backToMenu)
    {
        if (window == null) throw new ArgumentNullException(nameof(window));
        CancelUiRefresh();
        lastVersion = clientVersion;
        displayMode = 4;
        lastServers = null;
        uiServers = servers ?? Array.Empty<ServerDirectoryEntry>();
        uiDirectory = directory;
        uiWindow = window;
        uiState = state ?? string.Empty;
        uiSelectServer = selectServer;
        uiBackToMenu = backToMenu;
        nextUiRefreshAt = Time.unscaledTime + UiRefreshIntervalSeconds;
        legacyPanel.SetActive(false);
        primitiveSession ??= new ServerSelectorActionSession();
        primitiveSession.Configure(window, HandleUiAction);
        primitiveView ??= GetComponent<ServerPrimitiveView>() ?? gameObject.AddComponent<ServerPrimitiveView>();
        primitiveView.SetNavigation(_ => false);
        if (primitiveView.WindowRect == null)
            primitiveView.Initialize(root.transform, primitiveSession, null, window);
        else
            primitiveView.Apply(window);
        primitiveView.Open();
    }

    public void ShowError(string clientVersion, string message, Action retry)
    {
        ShowLegacyPanel();
        lastVersion = clientVersion;
        lastError = message;
        lastRetry = retry;
        displayMode = 3;
        version.text = GameLocalization.Text("Версия клиента: ") + clientVersion;
        status.text = string.IsNullOrWhiteSpace(message) ? GameLocalization.Text("Не удалось получить список серверов") :
            GameLocalization.Text(message);
        ClearEntries();
        retryButton.onClick.RemoveAllListeners();
        if (retry != null) retryButton.onClick.AddListener(() => retry());
        retryButton.gameObject.SetActive(true);
        if (mainMenuButton.gameObject.activeSelf)
            Place((RectTransform)mainMenuButton.transform, new Vector2(-175f, -250f), new Vector2(320f, 70f));
        else
            Place((RectTransform)retryButton.transform, new Vector2(0f, -250f), new Vector2(320f, 70f));
    }

    private static ServerDirectoryEntry FindServer(IReadOnlyList<ServerDirectoryEntry> servers, string id)
    {
        if (servers == null) return null;
        foreach (ServerDirectoryEntry server in servers)
            if (server != null && server.Id == id) return server;
        return null;
    }

    private void ShowLegacyPanel()
    {
        CancelUiRefresh();
        if (primitiveView != null) primitiveView.Close();
        if (legacyPanel != null) legacyPanel.SetActive(true);
    }

    private void HandleUiAction(string actionId, string selection)
    {
        if (actionId == "identity.back")
        {
            CancelUiRefresh();
            uiBackToMenu?.Invoke();
        }
        else if (actionId == "identity.connect")
        {
            ServerDirectoryEntry server = FindServer(uiServers, selection);
            if (server == null) return;
            CancelUiRefresh();
            uiSelectServer?.Invoke(server);
        }
        else RefreshUi(actionId, selection);
    }

    private void Update()
    {
        if (displayMode == 4 && !string.IsNullOrEmpty(uiState) &&
            root != null && root.activeInHierarchy &&
            primitiveView != null && primitiveView.IsOpen &&
            !uiRefreshRunning && Time.unscaledTime >= nextUiRefreshAt)
            RefreshUi(string.Empty, string.Empty);
    }

    private async void RefreshUi(string actionId, string selection)
    {
        if (uiDirectory == null || uiWindow == null || string.IsNullOrEmpty(uiState)) return;
        if (uiRefreshRunning)
        {
            if (string.IsNullOrEmpty(actionId)) return;
            CancelUiRefresh();
        }
        uiRefreshRunning = true;
        uiRefreshCancellation = new CancellationTokenSource();
        CancellationToken token = uiRefreshCancellation.Token;
        int generation = ++uiRefreshGeneration;
        try
        {
            ServerUiRefreshResult result = await uiDirectory.RefreshUiAsync(
                new ServerUiRefreshRequest(lastVersion, uiWindow.Id, uiWindow.Revision,
                    uiState, actionId, selection), token);
            if (token.IsCancellationRequested || generation != uiRefreshGeneration ||
                displayMode != 4 || root == null || !root.activeInHierarchy) return;
            if (result == null || !result.IsSuccess)
            {
                Debug.LogWarning($"Server UI refresh failed: {result?.Error ?? "no response"}");
                return;
            }
            uiState = result.UiState;
            if (!result.Changed) return;
            uiWindow = result.Window;
            var compatible = new List<ServerDirectoryEntry>();
            foreach (ServerDirectoryEntry server in result.Servers)
                if (server != null && NetworkManager.IsSupportedServerEndpoint(server.WebSocketUrl))
                    compatible.Add(server);
            uiServers = compatible;
            primitiveSession.Configure(uiWindow, HandleUiAction);
            primitiveView.Apply(uiWindow);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Debug.LogWarning($"Server UI refresh failed: {error.Message}"); }
        finally
        {
            if (generation == uiRefreshGeneration)
            {
                uiRefreshRunning = false;
                uiRefreshCancellation?.Dispose();
                uiRefreshCancellation = null;
                nextUiRefreshAt = Time.unscaledTime + UiRefreshIntervalSeconds;
            }
        }
    }

    private void CancelUiRefresh()
    {
        uiRefreshGeneration++;
        uiRefreshCancellation?.Cancel();
        uiRefreshCancellation?.Dispose();
        uiRefreshCancellation = null;
        uiRefreshRunning = false;
    }

    private void RefreshLanguage()
    {
        if (displayMode == 1) ShowLoading(lastVersion);
        else if (displayMode == 2 && lastServers != null) ShowServers(lastVersion, lastServers, lastSelectServer);
        else if (displayMode == 3) ShowError(lastVersion, lastError, lastRetry);
    }

    private void OnDestroy()
    {
        CancelUiRefresh();
        bindings.Dispose();
    }

    private void Build(Transform parent, Action showMainMenu)
    {
        root = CreatePanel(parent, "ServerBrowser", new Color(.055f, .075f, .105f, 1f));
        Stretch((RectTransform)root.transform);
        GameObject panel = CreatePanel(root.transform, "Panel", Color.white);
        legacyPanel = panel;
        RectTransform panelRect = (RectTransform)panel.transform;
        panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(.5f, .5f);
        panelRect.sizeDelta = new Vector2(800f, 650f);
        MinecraftGuiTheme.ApplyWindow(panel.GetComponent<Image>());

        TMP_Text title = CreateText(panel.transform, "Title", 38f, TextAlignmentOptions.Center);
        Place(title.rectTransform, new Vector2(0f, 258f), new Vector2(690f, 58f));
        LocalizedLabel.Bind(title, "Серверы");
        MinecraftTypography.ApplyStrong(title);
        version = CreateText(panel.transform, "ClientVersion", 20f, TextAlignmentOptions.Center);
        Place(version.rectTransform, new Vector2(0f, 213f), new Vector2(690f, 36f));
        status = CreateText(panel.transform, "Status", 24f, TextAlignmentOptions.Center);
        Place(status.rectTransform, new Vector2(0f, 165f), new Vector2(690f, 48f));

        GameObject scrollObject = CreatePanel(panel.transform, "ServerList", new Color(0f, 0f, 0f, .25f));
        RectTransform scroll = (RectTransform)scrollObject.transform;
        Place(scroll, new Vector2(0f, -26f), new Vector2(690f, 320f));
        ScrollRect scrollRect = scrollObject.AddComponent<ScrollRect>();
        GameObject viewportObject = CreatePanel(scroll, "Viewport", Color.white);
        RectTransform viewport = (RectTransform)viewportObject.transform;
        Stretch(viewport);
        viewportObject.AddComponent<Mask>().showMaskGraphic = false;
        GameObject contentObject = ClientGameUiElementFactory.Create(viewport, "Content", typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter));
        content = (RectTransform)contentObject.transform;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1f);
        content.offsetMin = new Vector2(20f, 0f);
        content.offsetMax = new Vector2(-20f, 0f);
        VerticalLayoutGroup layout = contentObject.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 14f;
        layout.padding = new RectOffset(0, 0, 14, 14);
        layout.childControlWidth = true;
        layout.childForceExpandWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = contentObject.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scrollRect.viewport = viewport;
        scrollRect.content = content;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;

        retryButton = MinecraftButtonFactory.Create(panel.transform, "RetryDirectory", null,
            "Обновить список", null, new Vector2(320f, 70f));
        Place((RectTransform)retryButton.transform, new Vector2(175f, -250f), new Vector2(320f, 70f));
        retryButton.gameObject.SetActive(false);
        mainMenuButton = MinecraftButtonFactory.Create(panel.transform, "MainMenu",
            () => showMainMenu?.Invoke(), "Главное меню", null, new Vector2(320f, 70f));
        Place((RectTransform)mainMenuButton.transform, new Vector2(-175f, -250f), new Vector2(320f, 70f));
        mainMenuButton.gameObject.SetActive(showMainMenu != null);
    }

    private void ClearEntries()
    {
        for (int index = content.childCount - 1; index >= 0; index--)
            Destroy(content.GetChild(index).gameObject);
    }

    private void CenterMainMenuButton()
    {
        if (mainMenuButton.gameObject.activeSelf)
            Place((RectTransform)mainMenuButton.transform, new Vector2(0f, -250f), new Vector2(320f, 70f));
    }

    private static GameObject CreatePanel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        value.GetComponent<Image>().color = color;
        return value;
    }

    private static TMP_Text CreateText(Transform parent, string name, float fontSize,
        TextAlignmentOptions alignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}

/// <summary>Validates startup primitive actions before dispatching them through the HTTP UI bridge.</summary>
internal sealed class ServerSelectorActionSession : IServerUiSession
{
    private ServerUiWindow window;
    private Action<string, string> dispatch;
    private IReadOnlyList<ServerUiWindow> windows = Array.Empty<ServerUiWindow>();

    public event Action<string> ServerUiNavigationRequested { add { } remove { } }
    public event Action ServerUiChanged;
    public long Coins => 0;
    public IReadOnlyList<ServerUiWindow> ServerUiWindows => windows;
    public IReadOnlyList<ServerUiEntryPoint> ServerUiEntryPoints => Array.Empty<ServerUiEntryPoint>();
    public IReadOnlyList<ServerUiBuiltInButton> ServerUiBuiltInButtons => Array.Empty<ServerUiBuiltInButton>();
    public IReadOnlyList<ServerUiHudWidget> ServerUiHudWidgets => Array.Empty<ServerUiHudWidget>();

    public void Configure(ServerUiWindow next, Action<string, string> actionDispatch)
    {
        window = next ?? throw new ArgumentNullException(nameof(next));
        windows = new[] { next };
        dispatch = actionDispatch;
        ServerUiChanged?.Invoke();
    }

    public bool TryGetServerUiWindow(string windowId, out ServerUiWindow value)
    {
        value = window != null && window.Id == windowId ? window : null;
        return value != null;
    }

    public SessionActionResult InvokeServerUiAction(string windowId, uint revision, string actionId, string selection)
    {
        if (window == null || window.Id != windowId || window.Revision != revision)
            return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
        foreach (ServerUiPrimitive primitive in window.ModalPrimitives.Count > 0
            ? window.ModalPrimitives : window.Primitives)
        {
            if (primitive.Kind == "input" && primitive.ChangeActionId == actionId &&
                primitive.Enabled && primitive.Visible && selection != null &&
                selection.Length <= primitive.MaxLength)
            {
                dispatch?.Invoke(actionId, selection);
                return SessionActionResult.Pending();
            }
            if (primitive.Behavior != "server" || !primitive.Enabled || !primitive.Visible ||
                primitive.ActionId != actionId ||
                (primitive.Kind != "button" && primitive.Kind != "tabs" && primitive.Kind != "toggle" &&
                 primitive.Kind != "slider" && primitive.Kind != "stepper" && primitive.Kind != "dropdown"))
                continue;
            if (selection == null || selection.Length > 80 ||
                (primitive.Kind == "tabs" || primitive.Kind == "dropdown"
                    ? Array.IndexOf(primitive.Options, selection) < 0
                    : string.IsNullOrEmpty(primitive.InputId) && primitive.Kind == "button" &&
                      primitive.Selection != selection))
                return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
            dispatch?.Invoke(actionId, selection);
            return SessionActionResult.Pending();
        }
        return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
    }
}
#endif
