using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Draws only the server displays belonging to currently requested online chunks.</summary>
public sealed class WorldDisplayView : MonoBehaviour
{
    private sealed class DisplayObject
    {
        public IClientGameUiWorldLayer Layer;
        public GameObject Root;
        public RectTransform Rect;
        public Image Background;
        public TextMeshProUGUI[] Labels;
        public JsonWorldDisplay Definition;
        public long ChunkKey;
        public uint Revision;
        public bool Billboard;
    }

    private const float PixelsPerWorldUnit = 100f;
    private readonly Dictionary<long, uint> activeGenerations = new Dictionary<long, uint>();
    private readonly Dictionary<string, DisplayObject> displays = new Dictionary<string, DisplayObject>(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> latestRevisions = new Dictionary<string, uint>(StringComparer.Ordinal);
    private ClientGameUiBindingScope languageBindings;
    private readonly ClientGameUiBindingScope networkBindings = new ClientGameUiBindingScope();
    private NetworkManager network;
    private Camera viewCamera;

    private void OnEnable()
    {
        languageBindings = new ClientGameUiBindingScope();
        languageBindings.Bind(() => GameLocalization.Changed += OnLanguageChanged,
            () => GameLocalization.Changed -= OnLanguageChanged);
        OnLanguageChanged();
    }

    private void OnDisable()
    {
        languageBindings?.Dispose();
        languageBindings = null;
    }

    private void OnLanguageChanged()
    {
        foreach (DisplayObject display in displays.Values)
            if (display.Root != null && display.Definition != null)
                for (int index = 0; index < display.Labels.Length; index++)
                    display.Labels[index].text = LocalizedText(display.Definition.texts[index]);
    }

    public void Initialize(NetworkManager source)
    {
        if (network != null) return;
        network = source ?? throw new ArgumentNullException(nameof(source));
        networkBindings.Bind(() => network.ChunkRequestSent += OnChunkRequest,
            () => network.ChunkRequestSent -= OnChunkRequest);
        networkBindings.Bind(() => network.ChunkReleaseSent += OnChunkRelease,
            () => network.ChunkReleaseSent -= OnChunkRelease);
        networkBindings.Bind(() => network.WorldDisplaySnapshotReceived += OnSnapshot,
            () => network.WorldDisplaySnapshotReceived -= OnSnapshot);
        networkBindings.Bind(() => network.WorldDisplayUpsertReceived += OnUpsert,
            () => network.WorldDisplayUpsertReceived -= OnUpsert);
        networkBindings.Bind(() => network.WorldDisplayRemoveReceived += OnRemove,
            () => network.WorldDisplayRemoveReceived -= OnRemove);
        networkBindings.Bind(() => network.ConnectionStateChanged += OnConnectionStateChanged,
            () => network.ConnectionStateChanged -= OnConnectionStateChanged);
    }

    private static long Key(int x, int z) => ((long)x << 32) | (uint)z;

    private void OnChunkRequest(int x, int z, uint generation)
    {
        long key = Key(x, z);
        if (activeGenerations.TryGetValue(key, out uint current) && current != generation)
            ClearChunk(key);
        activeGenerations[key] = generation;
    }

    private void OnChunkRelease(int x, int z, uint generation)
    {
        long key = Key(x, z);
        if (!activeGenerations.TryGetValue(key, out uint current) || current != generation) return;
        activeGenerations.Remove(key);
        ClearChunk(key);
    }

    private bool IsCurrent(JsonWelcomePayload payload)
    {
        return payload != null && activeGenerations.TryGetValue(Key(payload.chunkX, payload.chunkZ), out uint current) &&
            current == payload.generation;
    }

    private void OnSnapshot(JsonWelcomePayload payload)
    {
        if (!IsCurrent(payload)) return;
        long key = Key(payload.chunkX, payload.chunkZ);
        var present = new HashSet<string>(StringComparer.Ordinal);
        if (payload.displays != null)
            foreach (JsonWorldDisplay display in payload.displays)
            {
                if (display == null || string.IsNullOrEmpty(display.id) ||
                    display.chunkX != payload.chunkX || display.chunkZ != payload.chunkZ ||
                    !present.Add(display.id)) continue;
                Apply(display, key);
            }
        var obsolete = new List<string>();
        foreach (var pair in displays)
            if (pair.Value.ChunkKey == key && !present.Contains(pair.Key)) obsolete.Add(pair.Key);
        foreach (string id in obsolete) DestroyDisplay(id);
    }

    private void OnUpsert(JsonWelcomePayload payload)
    {
        if (!IsCurrent(payload) || payload.display == null ||
            payload.display.chunkX != payload.chunkX || payload.display.chunkZ != payload.chunkZ) return;
        Apply(payload.display, Key(payload.chunkX, payload.chunkZ));
    }

    private void OnRemove(JsonWelcomePayload payload)
    {
        if (!IsCurrent(payload) || string.IsNullOrEmpty(payload.id)) return;
        if (latestRevisions.TryGetValue(payload.id, out uint revision) && payload.revision < revision) return;
        latestRevisions[payload.id] = payload.revision;
        if (displays.TryGetValue(payload.id, out DisplayObject current) &&
            current.ChunkKey == Key(payload.chunkX, payload.chunkZ)) DestroyDisplay(payload.id);
    }

    private void Apply(JsonWorldDisplay definition, long chunkKey)
    {
        if (!Valid(definition, chunkKey)) return;
        if (latestRevisions.TryGetValue(definition.id, out uint revision) && definition.revision < revision) return;
        if (displays.TryGetValue(definition.id, out DisplayObject current) &&
            current.Revision == definition.revision && current.ChunkKey == chunkKey) return;
        if (current != null && current.Root != null && current.ChunkKey == chunkKey &&
            current.Labels.Length == definition.texts.Length)
        {
            UpdateDisplay(current, definition);
            latestRevisions[definition.id] = definition.revision;
            return;
        }
        DestroyDisplay(definition.id);
        DisplayObject created = CreateDisplay(definition, chunkKey);
        displays[definition.id] = created;
        latestRevisions[definition.id] = definition.revision;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool Valid(JsonWorldDisplay display, long chunkKey)
    {
        if (display == null || string.IsNullOrEmpty(display.id) || display.position == null ||
            display.orientation == null || display.texts == null || display.texts.Length > 16 ||
            !Finite(display.position.x) || !Finite(display.position.y) || !Finite(display.position.z) ||
            Key(Mathf.FloorToInt(display.position.x / 16f), Mathf.FloorToInt(display.position.z / 16f)) != chunkKey ||
            !Finite(display.width) || display.width < .1f || display.width > 128f ||
            !Finite(display.height) || display.height < .1f || display.height > 128f ||
            (display.orientation.mode != "billboard" && display.orientation.mode != "fixed") ||
            !ColorUtility.TryParseHtmlString(display.backgroundColor, out _)) return false;
        foreach (JsonWorldDisplayText text in display.texts)
            if (text == null || text.text == null || text.text.Length > 512 ||
                !Finite(text.x) || !Finite(text.y) || !Finite(text.width) || !Finite(text.height) ||
                text.x < 0 || text.y < 0 || text.width <= 0 || text.height <= 0 ||
                text.x + text.width > display.width || text.y + text.height > display.height ||
                !Finite(text.fontSize) || text.fontSize < 1 || text.fontSize > 256 ||
                !ColorUtility.TryParseHtmlString(text.color, out _)) return false;
        return true;
    }

    private DisplayObject CreateDisplay(JsonWorldDisplay definition, long chunkKey)
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.InitializeWorld(transform);
        IClientGameUiWorldLayer layer = ui.CreateWorldLayer(transform,
            "WorldDisplay_" + definition.id, PixelsPerWorldUnit);
        RectTransform rect = layer.Root;
        GameObject root = rect.gameObject;
        rect.position = new Vector3(definition.position.x, definition.position.y, definition.position.z);
        rect.pivot = new Vector2(.5f, 0f);
        rect.sizeDelta = new Vector2(definition.width, definition.height) * PixelsPerWorldUnit;
        rect.localScale = Vector3.one / PixelsPerWorldUnit;
        if (definition.orientation.mode == "fixed")
            rect.rotation = Quaternion.Euler(definition.orientation.pitch, definition.orientation.yaw,
                definition.orientation.roll);

        var surface = ClientGameUiElementFactory.Create(rect, "Background", typeof(CanvasRenderer), typeof(Image));
        RectTransform backgroundRect = (RectTransform)surface.transform;
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.offsetMin = Vector2.zero;
        backgroundRect.offsetMax = Vector2.zero;
        Image background = surface.GetComponent<Image>();
        ColorUtility.TryParseHtmlString(definition.backgroundColor, out Color backgroundColor);
        background.color = backgroundColor;
        background.raycastTarget = false;

        var labels = new TextMeshProUGUI[definition.texts.Length];
        for (int index = 0; index < labels.Length; index++) labels[index] = CreateText(rect);
        var display = new DisplayObject { Layer = layer, Root = root, Rect = rect, Background = background,
            Labels = labels, ChunkKey = chunkKey };
        UpdateDisplay(display, definition);
        return display;
    }

    private static void UpdateDisplay(DisplayObject display, JsonWorldDisplay definition)
    {
        display.Rect.position = new Vector3(definition.position.x, definition.position.y, definition.position.z);
        display.Rect.sizeDelta = new Vector2(definition.width, definition.height) * PixelsPerWorldUnit;
        display.Billboard = definition.orientation.mode == "billboard";
        if (!display.Billboard)
            display.Rect.rotation = Quaternion.Euler(definition.orientation.pitch, definition.orientation.yaw,
                definition.orientation.roll);
        ColorUtility.TryParseHtmlString(definition.backgroundColor, out Color backgroundColor);
        display.Background.color = backgroundColor;
        for (int index = 0; index < display.Labels.Length; index++)
            UpdateText(display.Labels[index], definition.texts[index]);
        display.Definition = definition;
        display.Revision = definition.revision;
    }

    private static TextMeshProUGUI CreateText(RectTransform parent)
    {
        var value = ClientGameUiElementFactory.Create(parent, "Text", typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)value.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        return value.GetComponent<TextMeshProUGUI>();
    }

    private static void UpdateText(TextMeshProUGUI label, JsonWorldDisplayText definition)
    {
        RectTransform rect = (RectTransform)label.transform;
        rect.anchoredPosition = new Vector2(definition.x, -definition.y) * PixelsPerWorldUnit;
        rect.sizeDelta = new Vector2(definition.width, definition.height) * PixelsPerWorldUnit;
        label.text = LocalizedText(definition);
        label.richText = false;
        label.fontSize = definition.fontSize;
        label.fontSizeMin = Mathf.Min(12f, definition.fontSize);
        label.fontSizeMax = definition.fontSize;
        label.enableAutoSizing = true;
        label.fontStyle = (definition.bold ? FontStyles.Bold : FontStyles.Normal) |
            (definition.italic ? FontStyles.Italic : FontStyles.Normal);
        ColorUtility.TryParseHtmlString(definition.color, out Color color);
        label.color = color;
        label.alignment = definition.align == "right" ? TextAlignmentOptions.TopRight :
            definition.align == "center" ? TextAlignmentOptions.Top : TextAlignmentOptions.TopLeft;
        label.characterSpacing = Mathf.Clamp(definition.characterSpacing, -20f, 100f);
        label.lineSpacing = Mathf.Clamp(definition.lineSpacing, -20f, 100f);
        label.textWrappingMode = definition.wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Truncate;
        label.raycastTarget = false;
    }

    private static string LocalizedText(JsonWorldDisplayText definition)
    {
        JsonLocalizedText translated = definition.textI18n;
        return translated != null && !string.IsNullOrEmpty(translated.ru) && !string.IsNullOrEmpty(translated.en) &&
            translated.ru.Length <= 512 && translated.en.Length <= 512
            ? GameLocalization.Select(translated.ru, translated.en)
            : GameLocalization.Text(definition.text);
    }

    private void LateUpdate()
    {
        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera == null) return;
        foreach (DisplayObject display in displays.Values)
        {
            if (!display.Billboard || display.Root == null) continue;
            // Unity's world-space Canvas shows its front on the local -Z side.
            Vector3 direction = display.Root.transform.position - viewCamera.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > .001f)
                display.Root.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }

    private void OnConnectionStateChanged(NetworkConnectionState state)
    {
        if (state == NetworkConnectionState.Reconnecting || state == NetworkConnectionState.Disconnecting ||
            state == NetworkConnectionState.Offline) Clear();
    }

    private void ClearChunk(long key)
    {
        var removed = new List<string>();
        foreach (var pair in displays)
            if (pair.Value.ChunkKey == key) removed.Add(pair.Key);
        foreach (string id in removed) DestroyDisplay(id);
    }

    private void DestroyDisplay(string id)
    {
        if (!displays.TryGetValue(id, out DisplayObject display)) return;
        displays.Remove(id);
        display.Layer?.Dispose();
    }

    private void Clear()
    {
        foreach (DisplayObject display in displays.Values)
            display.Layer?.Dispose();
        displays.Clear();
        activeGenerations.Clear();
        latestRevisions.Clear();
    }

    private void OnDestroy()
    {
        networkBindings.Dispose();
        languageBindings?.Dispose();
        Clear();
    }
}
