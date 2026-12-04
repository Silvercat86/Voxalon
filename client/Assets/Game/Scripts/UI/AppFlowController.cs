using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

public enum AppFlowState : byte
{
    Boot,
    MainMenu,
    ServerBrowser,
    Connecting,
    Synchronizing,
    Gameplay,
    Disconnected,
    Error,
}

public readonly struct AppFlowSnapshot
{
    public readonly AppFlowState State;
    public readonly ConnectionStatusKind ConnectionKind;
    public readonly string Message;
    public readonly bool CanRetry;

    public AppFlowSnapshot(AppFlowState state, ConnectionStatusKind connectionKind, string message, bool canRetry)
    {
        State = state;
        ConnectionKind = connectionKind;
        Message = message ?? string.Empty;
        CanRetry = canRetry;
    }
}

public interface IAppFlowPresentation
{
    string ScreenId { get; }
    void Apply(AppFlowSnapshot snapshot);
}

/// <summary>Contract for an optional product-provided server selection presentation.</summary>
public interface IServerBrowserPresentation
{
    string ScreenId { get; }
    void ShowLoading(string clientVersion);
    void ShowServerUi(string clientVersion, ServerUiWindow window, string uiState,
        IReadOnlyList<ServerDirectoryEntry> servers, IServerDirectorySource directory,
        Action<ServerDirectoryEntry> selectServer, Action backToMenu);
    void ShowServers(string clientVersion, IReadOnlyList<ServerDirectoryEntry> servers,
        Action<ServerDirectoryEntry> selectServer);
    void ShowError(string clientVersion, string message, Action retry);
}

/// <summary>Single owner of application-level state transitions inside the bootstrap scene.</summary>
public sealed class AppFlowController : MonoBehaviour
{
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private NetworkManager network;
    private AppScreenHost screens;
    private UiInputCoordinator input;
    private IAppFlowPresentation connectionPresentation;
    private IServerBrowserPresentation serverBrowserPresentation;
    private IServerDirectorySource serverDirectory;
    private Action beginOnlineSession;
    private string clientVersion;
    private CancellationTokenSource directoryCancellation;
    private bool initialized;
    private bool connectionStarted;

    public AppFlowState State { get; private set; } = AppFlowState.Boot;
    public event Action<AppFlowSnapshot> StateChanged;

    public void InitializeOnline(NetworkManager source, AppScreenHost screenHost, UiInputCoordinator inputCoordinator,
        IAppFlowPresentation connection, IServerBrowserPresentation serverBrowser,
        IServerDirectorySource directorySource, string version, Action beginSession)
    {
        if (initialized) return;
        initialized = true;
        network = source ?? throw new ArgumentNullException(nameof(source));
        screens = screenHost ?? throw new ArgumentNullException(nameof(screenHost));
        input = inputCoordinator ?? throw new ArgumentNullException(nameof(inputCoordinator));
        connectionPresentation = connection ?? throw new ArgumentNullException(nameof(connection));
        serverBrowserPresentation = serverBrowser ?? throw new ArgumentNullException(nameof(serverBrowser));
        serverDirectory = directorySource ?? throw new ArgumentNullException(nameof(directorySource));
        beginOnlineSession = beginSession ?? throw new ArgumentNullException(nameof(beginSession));
        clientVersion = string.IsNullOrWhiteSpace(version) ? "unknown" : version.Trim();
        bindings.Bind(() => network.ConnectionStatusChanged += OnConnectionStatusChanged,
            () => network.ConnectionStatusChanged -= OnConnectionStatusChanged);
        ShowServerBrowser();
    }

    public void InitializeSelectedOnline(NetworkManager source, AppScreenHost screenHost,
        UiInputCoordinator inputCoordinator, IAppFlowPresentation connection, Action beginSession)
    {
        if (initialized) return;
        initialized = true;
        network = source ?? throw new ArgumentNullException(nameof(source));
        screens = screenHost ?? throw new ArgumentNullException(nameof(screenHost));
        input = inputCoordinator ?? throw new ArgumentNullException(nameof(inputCoordinator));
        connectionPresentation = connection ?? throw new ArgumentNullException(nameof(connection));
        beginOnlineSession = beginSession ?? throw new ArgumentNullException(nameof(beginSession));
        bindings.Bind(() => network.ConnectionStatusChanged += OnConnectionStatusChanged,
            () => network.ConnectionStatusChanged -= OnConnectionStatusChanged);
        Transition(new AppFlowSnapshot(AppFlowState.Connecting, ConnectionStatusKind.Connecting,
            "Подключаемся к серверу…", false));
    }

    public void BeginSelectedOnlineSession()
    {
        if (!initialized || connectionStarted || beginOnlineSession == null) return;
        connectionStarted = true;
        beginOnlineSession();
    }

    public void InitializeOffline(AppScreenHost screenHost, UiInputCoordinator inputCoordinator)
    {
        if (initialized) return;
        initialized = true;
        screens = screenHost ?? throw new ArgumentNullException(nameof(screenHost));
        input = inputCoordinator ?? throw new ArgumentNullException(nameof(inputCoordinator));
        Transition(new AppFlowSnapshot(AppFlowState.Gameplay, ConnectionStatusKind.Ready, "Готово", false));
    }

    public static AppFlowState StateFor(ConnectionStatusKind status)
    {
        switch (status)
        {
            case ConnectionStatusKind.Ready: return AppFlowState.Gameplay;
            case ConnectionStatusKind.Synchronizing: return AppFlowState.Synchronizing;
            case ConnectionStatusKind.Failed:
            case ConnectionStatusKind.Incompatible:
            case ConnectionStatusKind.Banned:
            case ConnectionStatusKind.AuthenticationFailed:
                return AppFlowState.Error;
            case ConnectionStatusKind.Loading: return AppFlowState.Boot;
            default: return AppFlowState.Connecting;
        }
    }

    private void OnConnectionStatusChanged(ConnectionStatusInfo status)
    {
        if (State == AppFlowState.ServerBrowser) return;
        Transition(new AppFlowSnapshot(StateFor(status.Kind), status.Kind, status.Message, status.CanRetry));
    }

    public void ShowServerBrowser()
    {
        if (serverBrowserPresentation == null) return;
        if (connectionStarted) network.EndSession();
        connectionStarted = false;
        TransitionToScreen(new AppFlowSnapshot(AppFlowState.ServerBrowser, ConnectionStatusKind.Loading,
            "Получаем актуальный список серверов…", false), serverBrowserPresentation.ScreenId);
        serverBrowserPresentation.ShowLoading(clientVersion);
        RefreshServerDirectory();
    }

    private async void RefreshServerDirectory()
    {
        directoryCancellation?.Cancel();
        directoryCancellation?.Dispose();
        directoryCancellation = new CancellationTokenSource();
        CancellationToken token = directoryCancellation.Token;
        serverBrowserPresentation.ShowLoading(clientVersion);
        try
        {
            ServerDirectoryResult result = await serverDirectory.GetServersAsync(
                new ServerDirectoryRequest(clientVersion), token);
            if (token.IsCancellationRequested) return;
            if (result == null || !result.IsSuccess)
            {
                serverBrowserPresentation.ShowError(clientVersion,
                    result?.ErrorMessage ?? "Не удалось получить список серверов", RefreshServerDirectory);
                return;
            }

            var supported = new List<ServerDirectoryEntry>();
            foreach (ServerDirectoryEntry entry in result.Servers)
                if (entry != null && NetworkManager.IsSupportedServerEndpoint(entry.WebSocketUrl))
                    supported.Add(entry);
            if (supported.Count == 0)
            {
                serverBrowserPresentation.ShowError(clientVersion,
                    "Для этой версии пока нет доступных серверов", RefreshServerDirectory);
                return;
            }
            serverBrowserPresentation.ShowServers(clientVersion, supported, SelectServer);
        }
        catch (OperationCanceledException)
        {
            // A newer directory request or teardown replaced this result.
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Server directory failed: {exception.Message}");
            if (!token.IsCancellationRequested)
                serverBrowserPresentation.ShowError(clientVersion, "Не удалось получить список серверов",
                    RefreshServerDirectory);
        }
    }

    private void SelectServer(ServerDirectoryEntry server)
    {
        if (connectionStarted || server == null) return;
        if (!network.ConfigureServerEndpoint(server.WebSocketUrl, server.Id, server.SessionApiUrl, server.ClusterId))
        {
            serverBrowserPresentation.ShowError(clientVersion, "Сервер передал некорректный адрес",
                RefreshServerDirectory);
            return;
        }
        connectionStarted = true;
        Transition(new AppFlowSnapshot(AppFlowState.Connecting, ConnectionStatusKind.Connecting,
            "Подключаемся к серверу…", false));
        beginOnlineSession();
    }

    private void Transition(AppFlowSnapshot snapshot)
    {
        State = snapshot.State;
        bool blocksGameplay = snapshot.State != AppFlowState.Gameplay;
        if (blocksGameplay)
        {
            input.Acquire("application-screen");
            if (connectionPresentation != null) screens.ShowExclusive(connectionPresentation.ScreenId);
        }
        else
        {
            if (connectionPresentation != null) screens.Hide(connectionPresentation.ScreenId);
            input.Release("application-screen");
        }
        connectionPresentation?.Apply(snapshot);
        StateChanged?.Invoke(snapshot);
    }

    private void TransitionToScreen(AppFlowSnapshot snapshot, string screenId)
    {
        State = snapshot.State;
        input.Acquire("application-screen");
        screens.ShowExclusive(screenId);
        StateChanged?.Invoke(snapshot);
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        directoryCancellation?.Cancel();
        directoryCancellation?.Dispose();
    }
}
