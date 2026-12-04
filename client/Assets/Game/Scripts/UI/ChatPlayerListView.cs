#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Safe-text chat window for the existing server JSON messages.</summary>
public sealed class ChatPlayerListView : MonoBehaviour
{
    private const int MaximumMessages = 50;
    private const int MaximumPreviewMessages = 4;
    private const float PixelsPerUnitMultiplier = .3f;
    private const float PreviewFullyVisibleSeconds = 3f;
    private const float PreviewFadeSeconds = 7f;
    private const float PreviewStartOffset = 100f;
    private const float PreviewRowHeight = 52f;
    private const float ChatMessageFontSize = 31.5f;
    private const float PreviewMessageFontSize = 30f;
    private const float ChatInputFontSize = 33f;
    private readonly List<JsonChatMessage> messages = new List<JsonChatMessage>();
    private readonly List<PreviewEntry> previewEntries = new List<PreviewEntry>();
    private readonly List<TMP_Text> messageRows = new List<TMP_Text>();
    private NetworkManager network;
    private UiInputCoordinator inputCoordinator;
    private Func<bool> isDead;
    private GameObject panel;
    private IClientGameUiLayer chatLayer;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private RectTransform messageContent;
    private ScrollRect messageScrollRect;
    private TMP_InputField inputField;
    private Transform previewRoot;

    private sealed class PreviewEntry
    {
        public JsonChatMessage Message;
        public float ReceivedAt;
        public CanvasGroup CanvasGroup;
        public TMP_Text Text;
        public RectTransform Rect;
    }

    public void Initialize(NetworkManager source, Func<bool> playerDead, HudHost hud, UiInputCoordinator coordinator)
    {
        if (network != null) return;
        network = source ?? throw new ArgumentNullException(nameof(source));
        inputCoordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        isDead = playerDead ?? throw new ArgumentNullException(nameof(playerDead));
        Build();
        Button openButton = (hud ?? throw new ArgumentNullException(nameof(hud))).AddLocalButton("bottom_left_feed", "OpenChat",
            "Чат (T)", null, Open, 0, 1000, HudHost.StandardActionButtonSize);
        openButton.GetComponent<Image>().pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
        bindings.Bind(() => network.ChatHistoryReceived += OnHistory,
            () => network.ChatHistoryReceived -= OnHistory);
        bindings.Bind(() => network.ChatMessageReceived += OnMessage,
            () => network.ChatMessageReceived -= OnMessage);
        bindings.Bind(() => GameLocalization.Changed += OnLanguageChanged,
            () => GameLocalization.Changed -= OnLanguageChanged);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.T) && !inputField.isFocused) Open();
        if (Input.GetKeyDown(KeyCode.Escape) && panel.activeSelf) Close();
        UpdatePreviews();
    }

    public void Open()
    {
        if (!network.IsSessionReady || isDead()) return;
        panel.SetActive(true);
        ScrollToLatestMessage();
        inputCoordinator.Acquire("chat");
        inputField.ActivateInputField();
    }

    private void Close()
    {
        panel.SetActive(false);
        inputCoordinator.Release("chat");
    }

    private void Send()
    {
        string text = inputField.text?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;
        network.SendChat(text);
        inputField.text = string.Empty;
        inputField.ActivateInputField();
    }

    private void OnHistory(JsonChatMessage[] history)
    {
        messages.Clear();
        if (history != null) messages.AddRange(history);
        TrimMessages();
        RenderMessages(true);
    }

    private void OnMessage(JsonWelcomePayload payload)
    {
        if (payload == null) return;
        bool wasAtLatest = messageScrollRect == null || messageScrollRect.verticalNormalizedPosition <= .05f;
        messages.Add(new JsonChatMessage { playerId = payload.playerId, nickname = payload.nickname, entityId = payload.entityId,
            text = payload.text, textI18n = payload.textI18n, textColor = payload.textColor,
            highlightText = payload.highlightText, highlightColor = payload.highlightColor, sentAt = payload.serverTime });
        TrimMessages();
        RenderMessages(wasAtLatest);
        if (!panel.activeSelf) AddPreview(messages[messages.Count - 1]);
    }

    private void RenderMessages(bool scrollToBottom = false)
    {
        while (messageRows.Count < messages.Count)
        {
            TMP_Text row = CreateMessageRow(messageContent);
            messageRows.Add(row);
        }
        for (int i = 0; i < messageRows.Count; i++)
        {
            TMP_Text row = messageRows[i];
            bool active = i < messages.Count;
            row.gameObject.SetActive(active);
            if (!active) continue;
            var builder = new StringBuilder();
            AppendFormattedMessage(builder, messages[i]);
            row.text = builder.ToString();
        }
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(messageContent);
        if (scrollToBottom) ScrollToLatestMessage();
    }

    private static TMP_Text CreateMessageRow(RectTransform parent)
    {
        TMP_Text row = CreateText(parent, "ChatMessage", Vector2.zero, ChatMessageFontSize, TextAlignmentOptions.TopLeft);
        row.rectTransform.anchorMin = new Vector2(0f, 1f);
        row.rectTransform.anchorMax = new Vector2(1f, 1f);
        row.rectTransform.pivot = new Vector2(.5f, 1f);
        row.rectTransform.sizeDelta = new Vector2(0f, 0f);
        row.richText = true;
        row.raycastTarget = false;
        row.textWrappingMode = TextWrappingModes.Normal;
        row.overflowMode = TextOverflowModes.Overflow;
        return row;
    }

    private void ScrollToLatestMessage()
    {
        if (messageScrollRect == null || messageContent == null) return;
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(messageContent);
        messageScrollRect.verticalNormalizedPosition = 0f;
    }

    private static void AppendFormattedMessage(StringBuilder builder, JsonChatMessage message)
    {
        if (!string.Equals(message?.playerId, "server", StringComparison.Ordinal))
            builder.Append(EscapeRichText(DisplayName(message?.nickname, message?.playerId))).Append(": ");
        string text = GameLocalization.Select(message?.textI18n?.ru ?? message?.text,
            message?.textI18n?.en ?? message?.text);
        AppendStyledText(builder, text, message?.textColor, message?.highlightText, message?.highlightColor);
    }

    private void AddPreview(JsonChatMessage message)
    {
        var row = ClientGameUiElementFactory.Create(previewRoot, "MessagePreview", typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        RectTransform rect = (RectTransform)row.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.sizeDelta = new Vector2(720f, PreviewRowHeight);
        Image background = row.GetComponent<Image>();
        background.color = new Color(0f, 0f, 0f, .58f);
        background.raycastTarget = false;
        CanvasGroup group = row.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        TMP_Text label = CreateText(rect, "Message", new Vector2(696f, PreviewRowHeight - 8f), PreviewMessageFontSize, TextAlignmentOptions.MidlineLeft);
        label.richText = true;
        label.raycastTarget = false;
        label.rectTransform.anchoredPosition = new Vector2(12f, 4f);
        var builder = new StringBuilder();
        AppendFormattedMessage(builder, message);
        label.text = builder.ToString();

        previewEntries.Add(new PreviewEntry { Message = message, ReceivedAt = Time.unscaledTime,
            CanvasGroup = group, Text = label, Rect = rect });
        while (previewEntries.Count > MaximumPreviewMessages)
        {
            Destroy(previewEntries[0].Rect.gameObject);
            previewEntries.RemoveAt(0);
        }
        PositionPreviews();
    }

    private void UpdatePreviews()
    {
        float lifetime = PreviewFullyVisibleSeconds + PreviewFadeSeconds;
        for (int i = previewEntries.Count - 1; i >= 0; i--)
        {
            PreviewEntry entry = previewEntries[i];
            float age = Time.unscaledTime - entry.ReceivedAt;
            if (age >= lifetime)
            {
                Destroy(entry.Rect.gameObject);
                previewEntries.RemoveAt(i);
                continue;
            }
            entry.CanvasGroup.alpha = age <= PreviewFullyVisibleSeconds
                ? 1f
                : 1f - (age - PreviewFullyVisibleSeconds) / PreviewFadeSeconds;
        }
        PositionPreviews();
    }

    private void PositionPreviews()
    {
        for (int i = 0; i < previewEntries.Count; i++)
            previewEntries[i].Rect.anchoredPosition = new Vector2(0f,
                PreviewStartOffset + (previewEntries.Count - 1 - i) * PreviewRowHeight);
    }

    private static void AppendStyledText(StringBuilder builder, string text, string textColor,
        string highlightText, string highlightColor)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (TryColor(textColor, out string wholeColor))
        {
            builder.Append("<color=#").Append(wholeColor).Append(">").Append(EscapeRichText(text)).Append("</color>");
            return;
        }
        int highlightIndex = string.IsNullOrEmpty(highlightText) ? -1 : text.IndexOf(highlightText, StringComparison.Ordinal);
        if (highlightIndex < 0 || !TryColor(highlightColor, out string partialColor))
        {
            builder.Append(EscapeRichText(text));
            return;
        }
        builder.Append(EscapeRichText(text.Substring(0, highlightIndex)));
        builder.Append("<color=#").Append(partialColor).Append(">").Append(EscapeRichText(highlightText)).Append("</color>");
        builder.Append(EscapeRichText(text.Substring(highlightIndex + highlightText.Length)));
    }

    private static bool TryColor(string value, out string htmlColor)
    {
        htmlColor = null;
        if (string.IsNullOrWhiteSpace(value) || !ColorUtility.TryParseHtmlString(value, out Color color)) return false;
        htmlColor = ColorUtility.ToHtmlStringRGBA(color);
        return true;
    }

    private static string EscapeRichText(string value)
    {
        return (value ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    private void TrimMessages()
    {
        while (messages.Count > MaximumMessages) messages.RemoveAt(0);
    }

    private void Build()
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(transform);
        chatLayer = ui.CreateLayerHandle("RuntimeChatUI", 150);
        GameObject canvasObject = ((IUguiClientGameUiContainer)chatLayer.Root).RectTransform.gameObject;

        var previewContainer = ClientGameUiElementFactory.Create(canvasObject.transform, "ChatMessagePreviews");
        previewRoot = previewContainer.transform;
        RectTransform previewRect = (RectTransform)previewContainer.transform;
        previewRect.anchorMin = previewRect.anchorMax = previewRect.pivot = Vector2.zero;
        previewRect.anchoredPosition = new Vector2(28f, 28f);

        panel = CreatePanel(canvasObject.transform, "ChatPanel", new Vector2(798f, 455f));
        RectTransform root = (RectTransform)panel.transform;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0f, 0f);
        root.anchoredPosition = new Vector2(28f, 28f);
        MinecraftGuiTheme.ApplyWindow(panel.GetComponent<Image>());
        panel.GetComponent<Image>().pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
        GameObject messagesBackground = CreatePanel(root, "MessagesBackground", new Vector2(758f, 315f));
        RectTransform backgroundRect = (RectTransform)messagesBackground.transform;
        backgroundRect.anchorMin = backgroundRect.anchorMax = backgroundRect.pivot = new Vector2(0f, 0f);
        backgroundRect.anchoredPosition = new Vector2(20f, 94f);
        Image messagesBackgroundImage = messagesBackground.GetComponent<Image>();
        messagesBackgroundImage.color = new Color(0f, 0f, 0f, .55f);
        messagesBackgroundImage.raycastTarget = false;
        GameObject viewportObject = CreatePanel(root, "MessagesViewport", new Vector2(742f, 295f));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0f, 0f);
        viewport.anchoredPosition = new Vector2(28f, 104f);
        Image viewportImage = viewportObject.GetComponent<Image>();
        viewportImage.color = new Color(1f, 1f, 1f, .001f);
        viewportImage.raycastTarget = true;
        viewportObject.AddComponent<RectMask2D>();
        messageScrollRect = viewportObject.AddComponent<ScrollRect>();
        messageScrollRect.viewport = viewport;
        messageScrollRect.horizontal = false;
        messageScrollRect.vertical = true;
        messageScrollRect.movementType = ScrollRect.MovementType.Clamped;
        messageScrollRect.scrollSensitivity = 36f;

        var contentObject = ClientGameUiElementFactory.Create(viewport, "MessagesContent", typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        messageContent = (RectTransform)contentObject.transform;
        messageContent.anchorMin = new Vector2(0f, 1f);
        messageContent.anchorMax = new Vector2(1f, 1f);
        messageContent.pivot = new Vector2(.5f, 1f);
        messageContent.anchoredPosition = Vector2.zero;
        messageContent.sizeDelta = Vector2.zero;
        messageScrollRect.content = messageContent;
        VerticalLayoutGroup messageLayout = contentObject.GetComponent<VerticalLayoutGroup>();
        messageLayout.padding = new RectOffset(10, 10, 10, 10);
        messageLayout.spacing = 5f;
        messageLayout.childAlignment = TextAnchor.UpperLeft;
        messageLayout.childControlWidth = true;
        messageLayout.childControlHeight = true;
        messageLayout.childForceExpandWidth = true;
        messageLayout.childForceExpandHeight = false;
        ContentSizeFitter contentFitter = contentObject.GetComponent<ContentSizeFitter>();
        contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        inputField = CreateInput(root);
        inputField.GetComponent<RectTransform>().anchoredPosition = new Vector2(28f, 28f);
        inputField.onSubmit.AddListener(_ => Send());
        Button send = MinecraftButtonFactory.Create(root, "SendChat", Send, "Отправить", null, new Vector2(205f, 58f));
        send.GetComponent<Image>().pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
        RectTransform sendRect = (RectTransform)send.transform;
        sendRect.anchorMin = sendRect.anchorMax = sendRect.pivot = new Vector2(0f, 0f);
        sendRect.anchoredPosition = new Vector2(565f, 28f);
        Button close = MinecraftButtonFactory.Create(root, "CloseChat", Close, "×", null, new Vector2(58f, 58f));
        close.GetComponent<Image>().pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
        RectTransform closeRect = (RectTransform)close.transform;
        closeRect.anchorMin = closeRect.anchorMax = closeRect.pivot = new Vector2(1f, 1f);
        closeRect.anchoredPosition = new Vector2(-20f, -20f);
        panel.SetActive(false);
    }

    private static TMP_InputField CreateInput(Transform parent)
    {
        var root = CreatePanel(parent, "ChatInput", new Vector2(520f, 58f));
        RectTransform rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f);
        MinecraftGuiTheme.ApplyButtonSurface(root.GetComponent<Image>());
        root.GetComponent<Image>().pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
        TMP_InputField field = root.AddComponent<TMP_InputField>();
        var viewportObject = ClientGameUiElementFactory.Create(rect, "TextViewport", typeof(RectMask2D));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(14f, 6f);
        viewport.offsetMax = new Vector2(-14f, -6f);

        TMP_Text text = CreateText(viewport, "Text", Vector2.zero, ChatInputFontSize, TextAlignmentOptions.MidlineLeft);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.pivot = new Vector2(.5f, .5f);
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
        text.richText = false;
        text.raycastTarget = false;
        TMP_Text placeholder = CreateText(viewport, "Placeholder", Vector2.zero, ChatInputFontSize, TextAlignmentOptions.MidlineLeft);
        placeholder.rectTransform.anchorMin = Vector2.zero;
        placeholder.rectTransform.anchorMax = Vector2.one;
        placeholder.rectTransform.pivot = new Vector2(.5f, .5f);
        placeholder.rectTransform.offsetMin = Vector2.zero;
        placeholder.rectTransform.offsetMax = Vector2.zero;
        LocalizedLabel.Bind(placeholder, "Сообщение…");
        placeholder.color = new Color(1f, 1f, 1f, .45f);
        placeholder.raycastTarget = false;
        field.targetGraphic = root.GetComponent<Image>();
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = placeholder;
        field.customCaretColor = true;
        field.caretColor = Color.white;
        field.caretWidth = 2;
        field.characterLimit = 240;
        field.lineType = TMP_InputField.LineType.SingleLine;
        return field;
    }

    private static GameObject CreatePanel(Transform parent, string name, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        ((RectTransform)value.transform).sizeDelta = size;
        return value;
    }

    private static TMP_Text CreateText(Transform parent, string name, Vector2 size, float fontSize, TextAlignmentOptions alignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0f, 0f);
        text.rectTransform.sizeDelta = size;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = Color.white;
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    private static string DisplayName(string nickname, string playerId)
    {
        if (!string.IsNullOrWhiteSpace(nickname)) return nickname;
        if (string.IsNullOrWhiteSpace(playerId)) return GameLocalization.Text("Игрок");
        return GameLocalization.Text("Игрок ") + playerId.Substring(0, Mathf.Min(8, playerId.Length));
    }

    private void OnLanguageChanged()
    {
        RenderMessages();
        foreach (PreviewEntry entry in previewEntries)
        {
            var builder = new StringBuilder();
            AppendFormattedMessage(builder, entry.Message);
            entry.Text.text = builder.ToString();
        }
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        chatLayer?.Dispose();
    }
}
#endif
