using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>Account screen. Future profile sections such as skins belong in this screen.</summary>
public sealed class StartupAccountView : MonoBehaviour, IAppScreen
{
    public const string LastServerIdPreferenceKey = "voxalon_last_server_id";
    [Serializable] private sealed class SessionRequest
    { public string serverId; public string clusterId; public string clientVersion; }
#pragma warning disable CS0649 // JsonUtility populates these fields through reflection.
    [Serializable] private sealed class SessionResponse
    { public string nickname; public string identityCredential; }
#pragma warning restore CS0649
    [Serializable] private sealed class RenameRequest
    { public string nickname; }

    public string ScreenId => "account";
    public GameObject Root => root;

    private GameObject root;
    private Texture2D generatedBackground;
    private TMP_Text status;
    private TMP_InputField nicknameInput;
    private Button saveButton;
    private IServerDirectorySource directory;
    private Action returnToMenu;
    private CancellationTokenSource cancellation;
    private string nickname = string.Empty;
    private string clusterId = string.Empty;
    private string nicknameApiUrl = string.Empty;
    private bool busy;

    public void Initialize(AppScreenHost host, IServerDirectorySource serverDirectory, Action showMainMenu)
    {
        if (root != null) return;
        directory = serverDirectory ?? throw new ArgumentNullException(nameof(serverDirectory));
        returnToMenu = showMainMenu ?? throw new ArgumentNullException(nameof(showMainMenu));
        root = CreatePanel(host.SystemLayer, "AccountScreen", new Color(.055f, .075f, .105f, 1f));
        Stretch((RectTransform)root.transform);
        CreateOreBackground(root.transform);
        GameObject window = CreatePanel(root.transform, "AccountWindow", Color.white);
        RectTransform windowRect = (RectTransform)window.transform;
        Center(windowRect, new Vector2(760f, 500f), new Vector2(0f, 0f));
        MinecraftGuiTheme.ApplyWindow(window.GetComponent<Image>());

        TMP_Text heading = CreateText(windowRect, "Heading", 42f);
        Center(heading.rectTransform, new Vector2(650f, 65f), new Vector2(0f, 165f));
        LocalizedLabel.Bind(heading, "Аккаунт");

        status = CreateText(windowRect, "Status", 24f);
        Center(status.rectTransform, new Vector2(650f, 90f), new Vector2(0f, 105f));
        nicknameInput = CreateNicknameInput(windowRect);
        Center((RectTransform)nicknameInput.transform, new Vector2(580f, 70f), new Vector2(0f, 40f));

        TMP_Text hint = CreateText(windowRect, "NicknameHint", 19f);
        Center(hint.rectTransform, new Vector2(650f, 45f), new Vector2(0f, -22f));
        LocalizedLabel.Bind(hint, "Ник: 3–16 букв, цифр или _");

        saveButton = MinecraftButtonFactory.Create(windowRect, "SaveNickname", SaveNickname, "Сменить ник",
            null, new Vector2(420f, 68f));
        Center((RectTransform)saveButton.transform, new Vector2(420f, 68f), new Vector2(0f, -103f));
        Button back = MinecraftButtonFactory.Create(windowRect, "BackToMenu", Back, "Главное меню",
            null, new Vector2(420f, 68f));
        Center((RectTransform)back.transform, new Vector2(420f, 68f), new Vector2(0f, -188f));
        host.Register(this);
    }

    public void Open()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = new CancellationTokenSource();
        nickname = string.Empty;
        nicknameApiUrl = string.Empty;
        nicknameInput.text = string.Empty;
        SetBusy(true, "Загружаем аккаунт…");
        _ = LoadAsync(cancellation.Token);
    }

    private async Task LoadAsync(CancellationToken token)
    {
        try
        {
            ServerDirectoryResult result = await directory.GetServersAsync(
                new ServerDirectoryRequest(ServerCompatibility.ClientVersion,
                    ClientCloudPlayerPrefs.GetString(LastServerIdPreferenceKey, string.Empty)), token);
            token.ThrowIfCancellationRequested();
            if (result == null || !result.IsSuccess) throw new InvalidOperationException("account_unavailable");
            string lastServerId = ClientCloudPlayerPrefs.GetString(LastServerIdPreferenceKey, string.Empty);
            ServerDirectoryEntry server = result.Servers.FirstOrDefault(entry =>
                entry.Id == lastServerId && !string.IsNullOrWhiteSpace(entry.SessionApiUrl))
                ?? result.Servers.FirstOrDefault(entry => !string.IsNullOrWhiteSpace(entry.SessionApiUrl));
            if (server == null) throw new InvalidOperationException("account_unavailable");
            clusterId = server.ClusterId;
            string credential = NetworkManager.StoredIdentityCredential(clusterId);
            string sessionBody = JsonUtility.ToJson(new SessionRequest
            {
                serverId = server.Id, clusterId = clusterId, clientVersion = ServerCompatibility.ClientVersion
            });
            string responseBody = await PostJsonAsync(server.SessionApiUrl, sessionBody, credential, token);
            SessionResponse session = JsonUtility.FromJson<SessionResponse>(responseBody);
            if (session == null || string.IsNullOrWhiteSpace(session.nickname) ||
                string.IsNullOrWhiteSpace(session.identityCredential))
                throw new InvalidOperationException("account_unavailable");
            NetworkManager.StoreIdentityCredential(clusterId, session.identityCredential);
            int route = server.SessionApiUrl.IndexOf("/v1/guest/session", StringComparison.Ordinal);
            if (route < 0) throw new InvalidOperationException("account_unavailable");
            nicknameApiUrl = server.SessionApiUrl.Substring(0, route) + "/v1/account/nickname";
            nickname = session.nickname;
            nicknameInput.text = nickname;
            SetBusy(false, GameLocalization.Text("Ваш ник: ") + nickname);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Debug.LogWarning("Account load failed: " + exception.Message);
            if (!token.IsCancellationRequested) SetBusy(false, GameLocalization.Text("Не удалось загрузить аккаунт"));
        }
    }

    private async void SaveNickname()
    {
        if (busy || string.IsNullOrEmpty(nicknameApiUrl)) return;
        string requested = nicknameInput.text.Trim();
        if (requested == nickname) return;
        SetBusy(true, "Сохраняем ник…");
        try
        {
            string credential = NetworkManager.StoredIdentityCredential(clusterId);
            string responseBody = await PostJsonAsync(nicknameApiUrl,
                JsonUtility.ToJson(new RenameRequest { nickname = requested }), credential, cancellation.Token);
            SessionResponse result = JsonUtility.FromJson<SessionResponse>(responseBody);
            if (result == null || string.IsNullOrWhiteSpace(result.nickname))
                throw new InvalidOperationException("invalid_response");
            nickname = result.nickname;
            nicknameInput.text = nickname;
            SetBusy(false, GameLocalization.Text("Ваш ник: ") + nickname);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (cancellation == null || cancellation.IsCancellationRequested) return;
            string message = exception.Message.Contains("nickname_taken") ? "Этот ник уже занят" :
                exception.Message.Contains("invalid_nickname") ? "Некорректный ник" : "Не удалось сменить ник";
            SetBusy(false, GameLocalization.Text(message));
        }
    }

    private static async Task<string> PostJsonAsync(string url, string body, string credential, CancellationToken token)
    {
        using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        if (!string.IsNullOrWhiteSpace(credential))
            request.SetRequestHeader("Authorization", "Bearer " + credential);
        UnityWebRequestAsyncOperation operation = request.SendWebRequest();
        while (!operation.isDone)
        {
            if (token.IsCancellationRequested) { request.Abort(); token.ThrowIfCancellationRequested(); }
            await Task.Yield();
        }
        token.ThrowIfCancellationRequested();
        if (request.result != UnityWebRequest.Result.Success)
            throw new InvalidOperationException(request.downloadHandler.text ?? request.error);
        return request.downloadHandler.text;
    }

    private void SetBusy(bool value, string message)
    {
        busy = value;
        status.text = GameLocalization.Text(message);
        nicknameInput.interactable = !value && !string.IsNullOrEmpty(nicknameApiUrl);
        saveButton.interactable = nicknameInput.interactable;
    }

    private void Back()
    {
        cancellation?.Cancel();
        returnToMenu();
    }

    private void OnDestroy()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        if (generatedBackground != null) Destroy(generatedBackground);
    }

    private void CreateOreBackground(Transform parent)
    {
        generatedBackground = MainMenuOreBackgroundBuilder.Build();
        if (generatedBackground == null) return;
        var background = ClientGameUiElementFactory.Create(parent, "StoneOreBackground", typeof(CanvasRenderer),
            typeof(RawImage), typeof(AspectRatioFitter));
        RectTransform rect = (RectTransform)background.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(generatedBackground.width, generatedBackground.height);

        RawImage image = background.GetComponent<RawImage>();
        image.texture = generatedBackground;
        image.raycastTarget = false;
        AspectRatioFitter fitter = background.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = (float)generatedBackground.width / generatedBackground.height;
    }

    private static TMP_InputField CreateNicknameInput(Transform parent)
    {
        GameObject fieldRoot = CreatePanel(parent, "NicknameInput", Color.white);
        MinecraftGuiTheme.ApplyButtonSurface(fieldRoot.GetComponent<Image>());
        TMP_InputField field = fieldRoot.AddComponent<TMP_InputField>();
        TMP_Text text = CreateText(fieldRoot.transform, "NicknameText", 26f);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.rectTransform.anchorMin = new Vector2(0f, 0f);
        text.rectTransform.anchorMax = new Vector2(1f, 1f);
        text.rectTransform.offsetMin = new Vector2(20f, 5f);
        text.rectTransform.offsetMax = new Vector2(-20f, -5f);
        field.textViewport = (RectTransform)fieldRoot.transform;
        field.textComponent = text;
        field.characterLimit = 16;
        field.lineType = TMP_InputField.LineType.SingleLine;
        return field;
    }

    private static GameObject CreatePanel(Transform parent, string name, Color color)
    {
        var panel = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        panel.GetComponent<Image>().color = color;
        return panel;
    }

    private static TMP_Text CreateText(Transform parent, string name, float size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private static void Center(RectTransform rect, Vector2 size, Vector2 position)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
