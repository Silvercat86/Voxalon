using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Player-facing online connection state; it projects NetworkManager state only.</summary>
public sealed class ConnectionStatusView : MonoBehaviour, IAppScreen, IAppFlowPresentation
{
    public string ScreenId => "connection";
    public GameObject Root => blocker;
    private NetworkManager network;
    private AppScreenHost screenHost;
    private GameObject blocker;
    private TMP_Text title;
    private TMP_Text message;
    private Button retry;
    private Button mainMenu;
    private GameObject progressTrack;
    private Image progressFill;
    private bool animateProgress;
    private AppFlowSnapshot lastSnapshot;
    private bool hasSnapshot;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();

    public void Initialize(NetworkManager source, AppScreenHost host, Action showMainMenu)
    {
        if (network != null) return;
        network = source ?? throw new ArgumentNullException(nameof(source));
        screenHost = host ?? throw new ArgumentNullException(nameof(host));
        Build(showMainMenu);
        screenHost.Register(this);
        bindings.Bind(() => GameLocalization.Changed += RefreshLanguage,
            () => GameLocalization.Changed -= RefreshLanguage);
    }

    private void Update()
    {
        if (animateProgress && progressFill != null)
            progressFill.fillAmount = Mathf.Lerp(.18f, .82f, Mathf.PingPong(Time.unscaledTime * .65f, 1f));
    }

    public void Apply(AppFlowSnapshot snapshot)
    {
        lastSnapshot = snapshot;
        hasSnapshot = true;
        if (snapshot.State == AppFlowState.Gameplay) return;
        title.text = TitleFor(snapshot.ConnectionKind);
        message.text = GameLocalization.Text(snapshot.Message);
        retry.gameObject.SetActive(true);
        retry.interactable = snapshot.CanRetry;
        mainMenu.gameObject.SetActive(true);
        animateProgress = !snapshot.CanRetry;
        progressTrack.SetActive(animateProgress);
    }

    private void RefreshLanguage()
    {
        if (hasSnapshot) Apply(lastSnapshot);
    }

    private void Build(Action showMainMenu)
    {
        blocker = CreatePanel(screenHost.SystemLayer, "ConnectionBlocker", new Color(.055f, .075f, .105f, 1f));
        Stretch((RectTransform)blocker.transform);
        GameObject panel = CreatePanel(blocker.transform, "ConnectionPanel", Color.white);
        RectTransform panelRect = (RectTransform)panel.transform;
        panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(.5f, .5f);
        panelRect.sizeDelta = new Vector2(760f, 300f);
        MinecraftGuiTheme.ApplyWindow(panel.GetComponent<Image>());
        title = CreateText(panel.transform, "Title", new Vector2(650f, 60f), 38f, TextAlignmentOptions.Center);
        MinecraftTypography.ApplyStrong(title);
        title.rectTransform.anchoredPosition = new Vector2(0f, 72f);
        message = CreateText(panel.transform, "Message", new Vector2(650f, 90f), 24f, TextAlignmentOptions.Center);
        message.rectTransform.anchoredPosition = new Vector2(0f, -4f);
        progressTrack = CreatePanel(panel.transform, "IndeterminateProgress", new Color(.08f, .08f, .08f, .85f));
        RectTransform progressRect = (RectTransform)progressTrack.transform;
        progressRect.anchorMin = progressRect.anchorMax = progressRect.pivot = new Vector2(.5f, .5f);
        progressRect.anchoredPosition = new Vector2(0f, -66f);
        progressRect.sizeDelta = new Vector2(520f, 18f);
        GameObject fill = CreatePanel(progressTrack.transform, "Fill", new Color(.4f, .78f, 1f, 1f));
        RectTransform fillRect = (RectTransform)fill.transform;
        Stretch(fillRect);
        progressFill = fill.GetComponent<Image>();
        progressFill.type = Image.Type.Filled;
        progressFill.fillMethod = Image.FillMethod.Horizontal;
        progressFill.fillOrigin = 0;
        retry = MinecraftButtonFactory.Create(panel.transform, "RetryConnection", () => network.RetryConnection(),
            "Повторить", null, new Vector2(260f, 70f));
        MinecraftGuiTheme.ApplyDisabledButtonSurface(retry);
        RectTransform retryRect = (RectTransform)retry.transform;
        retryRect.anchorMin = retryRect.anchorMax = retryRect.pivot = new Vector2(.5f, .5f);
        retryRect.anchoredPosition = new Vector2(-145f, -104f);
        mainMenu = MinecraftButtonFactory.Create(panel.transform, "ReturnToMainMenu", () => showMainMenu?.Invoke(),
            "Главное меню", null, new Vector2(260f, 70f));
        RectTransform mainMenuRect = (RectTransform)mainMenu.transform;
        mainMenuRect.anchorMin = mainMenuRect.anchorMax = mainMenuRect.pivot = new Vector2(.5f, .5f);
        mainMenuRect.anchoredPosition = new Vector2(145f, -104f);
        mainMenu.gameObject.SetActive(false);
    }

    private static GameObject CreatePanel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        value.GetComponent<Image>().color = color;
        return value;
    }

    private static TMP_Text CreateText(Transform parent, string name, Vector2 size, float fontSize, TextAlignmentOptions alignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(.5f, .5f);
        text.rectTransform.sizeDelta = size;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = Color.white;
        text.richText = false;
        return text;
    }

    private static string TitleFor(ConnectionStatusKind kind)
    {
        switch (kind)
        {
            case ConnectionStatusKind.Reconnecting: return GameLocalization.Text("Переподключение");
            case ConnectionStatusKind.Incompatible: return GameLocalization.Text("Несовместимая версия");
            case ConnectionStatusKind.Banned: return GameLocalization.Text("Доступ ограничен");
            case ConnectionStatusKind.AuthenticationFailed: return GameLocalization.Text("Ошибка входа");
            case ConnectionStatusKind.Failed: return GameLocalization.Text("Подключение не удалось");
            case ConnectionStatusKind.Synchronizing: return GameLocalization.Text("Синхронизация");
            case ConnectionStatusKind.CheckingContent: return GameLocalization.Text("Проверка игры");
            case ConnectionStatusKind.Joining: return GameLocalization.Text("Вход в мир");
            case ConnectionStatusKind.Connecting: return GameLocalization.Text("Подключение");
            default: return GameLocalization.Text("Загрузка");
        }
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void OnDestroy()
    {
        bindings.Dispose();
    }
}
