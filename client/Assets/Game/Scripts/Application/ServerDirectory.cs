using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NativeWebSocket;
using UnityEngine;
using UnityEngine.Networking;

public readonly struct ServerDirectoryRequest
{
    public readonly string ClientVersion;
    public readonly string RecentServerId;

    public ServerDirectoryRequest(string clientVersion, string recentServerId = "")
    {
        ClientVersion = string.IsNullOrWhiteSpace(clientVersion) ? "unknown" : clientVersion.Trim();
        RecentServerId = recentServerId ?? string.Empty;
    }
}

public enum ServerDirectoryLaunchMode : byte { Direct, Select, Unavailable }

public sealed class ServerDirectoryEntry
{
    public string Id { get; }
    private readonly LocalizedValue name;
    private readonly LocalizedValue description;
    public string Name => name.Text;
    public string Description => description.Text;
    public string ClusterId { get; }
    public string WebSocketUrl { get; }
    public string SessionApiUrl { get; }

    public ServerDirectoryEntry(string id, string name, string description, string webSocketUrl,
        string sessionApiUrl = "", string clusterId = "local",
        string nameEn = null, string descriptionEn = null,
        string nameRu = null, string descriptionRu = null)
    {
        Id = id ?? string.Empty;
        this.name = new LocalizedValue(name, nameRu ?? name, nameEn ?? GameLocalization.EnglishFor(name));
        this.description = new LocalizedValue(description, descriptionRu ?? description,
            descriptionEn ?? GameLocalization.EnglishFor(description));
        ClusterId = string.IsNullOrWhiteSpace(clusterId) ? "local" : clusterId.Trim();
        WebSocketUrl = webSocketUrl ?? string.Empty;
        SessionApiUrl = sessionApiUrl ?? string.Empty;
    }
}

public sealed class ServerDirectoryResult
{
    private static readonly IReadOnlyList<ServerDirectoryEntry> Empty = Array.Empty<ServerDirectoryEntry>();

    public IReadOnlyList<ServerDirectoryEntry> Servers { get; }
    public string ErrorMessage { get; }
    public ServerDirectoryLaunchMode LaunchMode { get; }
    public string DirectServerId { get; }
    public ServerUiWindow ServerSelectorWindow { get; }
    public string UiState { get; }
    public bool IsSuccess => string.IsNullOrEmpty(ErrorMessage);

    private ServerDirectoryResult(IReadOnlyList<ServerDirectoryEntry> servers, string errorMessage,
        ServerDirectoryLaunchMode launchMode, string directServerId, ServerUiWindow serverSelectorWindow,
        string uiState)
    {
        Servers = servers ?? Empty;
        ErrorMessage = errorMessage ?? string.Empty;
        LaunchMode = launchMode;
        DirectServerId = directServerId ?? string.Empty;
        ServerSelectorWindow = serverSelectorWindow;
        UiState = uiState ?? string.Empty;
    }

    public static ServerDirectoryResult Success(IReadOnlyList<ServerDirectoryEntry> servers,
        ServerDirectoryLaunchMode launchMode = ServerDirectoryLaunchMode.Select, string directServerId = "",
        ServerUiWindow serverSelectorWindow = null, string uiState = "") =>
        new ServerDirectoryResult(servers, string.Empty, launchMode, directServerId, serverSelectorWindow, uiState);

    public static ServerDirectoryResult Failure(string message) =>
        new ServerDirectoryResult(Empty, string.IsNullOrWhiteSpace(message)
            ? "Не удалось получить список серверов"
            : message, ServerDirectoryLaunchMode.Unavailable, string.Empty, null, string.Empty);
}

public readonly struct ServerUiRefreshRequest
{
    public readonly string ClientVersion, WindowId, UiState, ActionId, Selection;
    public readonly uint Revision;

    public ServerUiRefreshRequest(string clientVersion, string windowId, uint revision,
        string uiState, string actionId, string selection)
    {
        ClientVersion = clientVersion ?? string.Empty;
        WindowId = windowId ?? string.Empty;
        Revision = revision;
        UiState = uiState ?? string.Empty;
        ActionId = actionId ?? string.Empty;
        Selection = selection ?? string.Empty;
    }
}

public sealed class ServerUiRefreshResult
{
    public bool IsSuccess { get; }
    public bool Changed { get; }
    public ServerUiWindow Window { get; }
    public IReadOnlyList<ServerDirectoryEntry> Servers { get; }
    public string UiState { get; }
    public string Error { get; }

    private ServerUiRefreshResult(bool changed, ServerUiWindow window,
        IReadOnlyList<ServerDirectoryEntry> servers, string uiState, string error)
    {
        Changed = changed; Window = window; Servers = servers;
        UiState = uiState ?? string.Empty; Error = error ?? string.Empty;
        IsSuccess = Error.Length == 0;
    }

    public static ServerUiRefreshResult Success(bool changed, ServerUiWindow window,
        IReadOnlyList<ServerDirectoryEntry> servers, string uiState) =>
        new ServerUiRefreshResult(changed, window, servers, uiState, string.Empty);

    public static ServerUiRefreshResult Failure(string error) =>
        new ServerUiRefreshResult(false, null, null, string.Empty,
            string.IsNullOrWhiteSpace(error) ? "UI refresh failed" : error);
}

/// <summary>
/// Boundary for a version-aware server directory. A future HTTP implementation should send
/// ServerDirectoryRequest.ClientVersion and return only compatible endpoints.
/// </summary>
public interface IServerDirectorySource
{
    Task<ServerDirectoryResult> GetServersAsync(ServerDirectoryRequest request, CancellationToken cancellationToken);
    Task<ServerUiRefreshResult> RefreshUiAsync(ServerUiRefreshRequest request, CancellationToken cancellationToken);
}

/// <summary>Checks that a listed game endpoint accepts a WebSocket handshake.</summary>
public static class ServerAvailabilityProbe
{
    public static async Task<bool> IsReachableAsync(ServerDirectoryEntry entry, CancellationToken token)
    {
        if (entry == null || !NetworkManager.IsSupportedServerEndpoint(entry.WebSocketUrl)) return false;
        WebSocket socket = null;
        try
        {
#if UNITY_EDITOR
            socket = new WebSocket(entry.WebSocketUrl,
                new Dictionary<string, string> { ["Origin"] = "http://localhost:8080" });
#else
            socket = new WebSocket(entry.WebSocketUrl);
#endif
            var opened = new TaskCompletionSource<bool>();
            socket.OnOpen += () => opened.TrySetResult(true);
            socket.OnError += _ => opened.TrySetResult(false);
            socket.OnClose += _ => opened.TrySetResult(false);
            // NativeWebSocket's desktop Connect task lasts until the receive loop exits.
            // OnOpen, rather than Connect completion, confirms the handshake on both targets.
            _ = socket.Connect();
            Task completed = await Task.WhenAny(opened.Task, Task.Delay(7000, token));
            token.ThrowIfCancellationRequested();
            return completed == opened.Task && opened.Task.Result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return false; }
        finally
        {
            if (socket != null)
            {
                try
                {
                    await Task.WhenAny(socket.Close(), Task.Delay(500));
                }
                catch (Exception) { }
                try { socket.CancelConnection(); }
                catch (Exception) { }
            }
        }
    }
}

/// <summary>Local-only directory for running the standalone development server.</summary>
public sealed class LocalServerDirectorySource : IServerDirectorySource
{
    private static readonly IReadOnlyList<ServerDirectoryEntry> Servers = new[]
    {
        new ServerDirectoryEntry("local", "Локальный сервер", "Сервер для локальной разработки",
            "ws://localhost:3000"),
    };

    public Task<ServerDirectoryResult> GetServersAsync(ServerDirectoryRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ServerDirectoryResult.Success(Servers,
            ServerDirectoryLaunchMode.Direct, Servers[0].Id));
    }

    public Task<ServerUiRefreshResult> RefreshUiAsync(ServerUiRefreshRequest request,
        CancellationToken cancellationToken) =>
        Task.FromResult(ServerUiRefreshResult.Failure("UI refresh is unavailable"));
}

#pragma warning disable CS0649 // JsonUtility populates these DTO fields through reflection.
[Serializable]
internal sealed class ServerDirectoryDocument
{
    public ServerDirectoryItem[] servers;
    public string launchMode;
    public string directServerId;
    public uint uiRevision;
    public string uiState;
    public JsonServerUiWindow serverSelectorWindow;
}

[Serializable]
internal sealed class ServerUiRefreshRequestDocument
{
    public string clientVersion, windowId, uiState, actionId, selection;
    public uint revision;
    public int uiVersion = 1;
}

[Serializable]
internal sealed class ServerUiRefreshDocument
{
    public string windowId, uiState;
    public uint uiRevision;
    public bool changed;
    public JsonServerUiWindow window;
    public ServerDirectoryItem[] servers;
}

[Serializable]
internal sealed class ServerDirectoryItem
{
    public string id;
    public string clusterId;
    public string name;
    public JsonLocalizedText nameI18n;
    public string description;
    public JsonLocalizedText descriptionI18n;
    public string webSocketUrl;
    public string sessionApiUrl;
}
#pragma warning restore CS0649

/// <summary>Production directory and session boundary owned by the Voxalon HTTP service.</summary>
public sealed class HttpServerDirectorySource : IServerDirectorySource
{
    private readonly string baseUrl;
    private readonly bool includeLocalDevelopmentServer;
    private readonly bool localOnly;

    public HttpServerDirectorySource(string baseUrl, bool includeLocalDevelopmentServer, bool localOnly = false)
    {
        this.baseUrl = (baseUrl ?? string.Empty).TrimEnd('/');
        this.includeLocalDevelopmentServer = includeLocalDevelopmentServer;
        this.localOnly = localOnly;
    }

    public async Task<ServerDirectoryResult> GetServersAsync(ServerDirectoryRequest request,
        CancellationToken cancellationToken)
    {
        var result = new List<ServerDirectoryEntry>();
        if (includeLocalDevelopmentServer)
            result.Add(new ServerDirectoryEntry("local-docker", "Локальный Docker", "Локальный мир с аккаунтами",
                "ws://localhost:3000", "http://localhost:3100/v1/guest/session", "local-test"));
        if (localOnly) return ServerDirectoryResult.Success(result, ServerDirectoryLaunchMode.Direct,
            result.Count > 0 ? result[0].Id : string.Empty);

        using var webRequest = UnityWebRequest.Get(
            $"{baseUrl}/v1/servers?clientVersion={UnityWebRequest.EscapeURL(request.ClientVersion)}" +
            $"&uiVersion=1&recentServerId={UnityWebRequest.EscapeURL(request.RecentServerId)}");
        webRequest.timeout = 8;
        UnityWebRequestAsyncOperation operation = webRequest.SendWebRequest();
        while (!operation.isDone)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                webRequest.Abort();
                cancellationToken.ThrowIfCancellationRequested();
            }
            await Task.Yield();
        }
        if (webRequest.result != UnityWebRequest.Result.Success)
        {
            if (result.Count > 0) return ServerDirectoryResult.Success(result,
                ServerDirectoryLaunchMode.Direct, result[0].Id);
            return ServerDirectoryResult.Failure($"{GameLocalization.Text("Не удалось получить список серверов")}: {webRequest.error}");
        }
        ServerDirectoryDocument document = JsonUtility.FromJson<ServerDirectoryDocument>(webRequest.downloadHandler.text);
        if (document?.servers != null) result.AddRange(ConvertServers(document.servers));
        ServerDirectoryLaunchMode launchMode = document?.launchMode == "direct"
            ? ServerDirectoryLaunchMode.Direct
            : document?.launchMode == "unavailable" ? ServerDirectoryLaunchMode.Unavailable
            : ServerDirectoryLaunchMode.Select;
        ServerUiWindow selectorWindow = null;
        // JsonUtility can instantiate an empty nested DTO when an older directory omits this field.
        if (!string.IsNullOrWhiteSpace(document?.serverSelectorWindow?.id))
        {
            if (!OnlineGameSession.TryConvertServerUiWindow(document.serverSelectorWindow,
                document.uiRevision == 0 ? 1 : document.uiRevision, out selectorWindow))
                return ServerDirectoryResult.Failure("Некорректное описание меню серверов");
        }
        return ServerDirectoryResult.Success(result, launchMode, document?.directServerId,
            selectorWindow, document?.uiState);
    }

    public async Task<ServerUiRefreshResult> RefreshUiAsync(ServerUiRefreshRequest input,
        CancellationToken cancellationToken)
    {
        var body = new ServerUiRefreshRequestDocument
        {
            clientVersion = input.ClientVersion, windowId = input.WindowId, revision = input.Revision,
            uiState = input.UiState, actionId = input.ActionId, selection = input.Selection,
        };
        using var request = new UnityWebRequest($"{baseUrl}/v1/ui/refresh", UnityWebRequest.kHttpVerbPOST);
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.timeout = 8;
        UnityWebRequestAsyncOperation operation = request.SendWebRequest();
        while (!operation.isDone)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                request.Abort();
                cancellationToken.ThrowIfCancellationRequested();
            }
            await Task.Yield();
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (request.result != UnityWebRequest.Result.Success)
            return ServerUiRefreshResult.Failure(request.error);
        ServerUiRefreshDocument document;
        try { document = JsonUtility.FromJson<ServerUiRefreshDocument>(request.downloadHandler.text); }
        catch (Exception) { return ServerUiRefreshResult.Failure("Invalid UI refresh response"); }
        if (document == null || document.windowId != input.WindowId || document.uiRevision == 0 ||
            string.IsNullOrEmpty(document.uiState))
            return ServerUiRefreshResult.Failure("Invalid UI refresh response");
        if (!document.changed)
            return ServerUiRefreshResult.Success(false, null, null, document.uiState);
        if (document.window == null || document.servers == null ||
            !OnlineGameSession.TryConvertServerUiWindow(document.window, document.uiRevision,
                out ServerUiWindow window) || window.Id != input.WindowId)
            return ServerUiRefreshResult.Failure("Invalid UI refresh window");
        return ServerUiRefreshResult.Success(true, window, ConvertServers(document.servers), document.uiState);
    }

    private List<ServerDirectoryEntry> ConvertServers(ServerDirectoryItem[] items)
    {
        var result = new List<ServerDirectoryEntry>();
        foreach (ServerDirectoryItem item in items)
            if (item != null)
                result.Add(new ServerDirectoryEntry(item.id, item.name, item.description, item.webSocketUrl,
                    string.IsNullOrWhiteSpace(item.sessionApiUrl) ? $"{baseUrl}/v1/guest/session" : item.sessionApiUrl.Trim(),
                    item.clusterId, item.nameI18n?.en, item.descriptionI18n?.en,
                    item.nameI18n?.ru, item.descriptionI18n?.ru));
        return result;
    }
}
