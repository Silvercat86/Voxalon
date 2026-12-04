#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Renders the server's complete set of active events in the shared HUD lane.</summary>
public sealed class ServerEventUiView : MonoBehaviour
{
    private sealed class Card
    {
        public GameObject Root;
        public TMP_Text TitleLabel;
        public TMP_Text TimerLabel;
        public TMP_Text Status;
        public RectTransform RadarArrow;
        public TMP_Text RadarDistance;
        public bool UsesLegacyLayout;
        public LocalizedValue Title;
        public LocalizedValue Description;
        public string Kind;
        public bool HasLocation;
        public int X, Y, Z;
        public bool HasTarget;
        public int TargetX, TargetZ;
        public bool HasDeadline;
        public double LocalEndTime;
        public int LastRemaining = int.MinValue;
        public int LastDistance = int.MinValue;
    }

    private readonly Dictionary<string, Card> cards = new Dictionary<string, Card>(StringComparer.Ordinal);
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private NetworkManager network;
    private RectTransform lane;
    private Transform player;

    public void Initialize(NetworkManager source, HudHost hud, Transform playerTransform)
    {
        if (network != null) return;
        network = source ?? throw new ArgumentNullException(nameof(source));
        player = playerTransform ?? throw new ArgumentNullException(nameof(playerTransform));
        lane = hud != null ? hud.EventZone : null;
        if (lane == null) throw new ArgumentNullException(nameof(hud));
        bindings.Bind(() => network.EventUiStateReceived += OnState,
            () => network.EventUiStateReceived -= OnState);
        bindings.Bind(() => network.SessionInterrupted += Clear,
            () => network.SessionInterrupted -= Clear);
        bindings.Bind(() => GameLocalization.Changed += RefreshLanguage,
            () => GameLocalization.Changed -= RefreshLanguage);
    }

    private void OnState(JsonWelcomePayload payload)
    {
        Clear();
        var present = new HashSet<string>(StringComparer.Ordinal);
        if (payload?.events != null)
            foreach (JsonEventUiEntry entry in payload.events)
            {
                if (entry == null || string.IsNullOrEmpty(entry.id) || !present.Add(entry.id)) continue;
                Card card = CreateCard(entry);
                cards.Add(entry.id, card);
                card.Title = new LocalizedValue(entry.title, entry.titleI18n?.ru, entry.titleI18n?.en);
                card.Description = new LocalizedValue(entry.description, entry.descriptionI18n?.ru,
                    entry.descriptionI18n?.en);
                card.Kind = entry.kind;
                card.HasLocation = entry.hasLocation;
                card.X = entry.x; card.Y = entry.y; card.Z = entry.z;
                card.HasTarget = entry.hasTarget || (card.UsesLegacyLayout && entry.kind == "meteor" && entry.hasLocation);
                card.TargetX = entry.hasTarget ? entry.targetX : entry.x;
                card.TargetZ = entry.hasTarget ? entry.targetZ : entry.z;
                card.HasDeadline = entry.hasDeadline;
                card.LocalEndTime = Time.realtimeSinceStartupAsDouble +
                    Math.Max(0d, entry.endsAt - payload.serverTime) / 1000d;
                card.LastRemaining = int.MinValue;
                card.Root.GetComponent<HudElementLayout>().Configure(entry.id, entry.order, 0);
                UpdateCard(card);
            }
        lane.GetComponent<HudLaneLayout>().MarkDirty();
    }

    private Card CreateCard(JsonEventUiEntry entry)
    {
        bool serverLayout = entry.template == "event_card_v1" && entry.zone == "top_center_events" &&
            entry.background == "button_pressed" && entry.width >= 200f && entry.width <= 800f &&
            entry.height >= 64f && entry.height <= 300f && entry.primitives != null &&
            entry.primitives.Length > 0 && entry.primitives.Length <= 8;
        float width = serverLayout ? entry.width : 560f;
        float height = serverLayout ? entry.height : 128f;
        JsonEventUiPrimitive[] primitives = serverLayout ? entry.primitives : LegacyPrimitives();
        var root = ClientGameUiElementFactory.Create(lane, "Event_" + entry.id, typeof(CanvasRenderer),
            typeof(Image), typeof(HudElementLayout));
        RectTransform rect = (RectTransform)root.transform;
        rect.sizeDelta = new Vector2(width, height);
        Image background = root.GetComponent<Image>();
        MinecraftGuiTheme.ApplyPressedButtonSurface(background);
        if (!string.IsNullOrEmpty(entry.backgroundTint) &&
            ColorUtility.TryParseHtmlString(entry.backgroundTint, out Color backgroundTint))
            background.color = backgroundTint;
        background.raycastTarget = false;
        var card = new Card { Root = root, UsesLegacyLayout = !serverLayout };
        foreach (JsonEventUiPrimitive primitive in primitives)
        {
            if (primitive == null || primitive.x < 0f || primitive.y < 0f || primitive.width <= 0f ||
                primitive.height <= 0f || primitive.x + primitive.width > width ||
                primitive.y + primitive.height > height) continue;
            switch (primitive.kind)
            {
                case "title":
                    if (card.TitleLabel == null) card.TitleLabel = CreateText(rect, primitive);
                    break;
                case "timer":
                    if (card.TimerLabel == null) card.TimerLabel = CreateText(rect, primitive);
                    break;
                case "status":
                    if (card.Status == null) card.Status = CreateText(rect, primitive);
                    break;
                case "distance":
                    if (card.RadarDistance == null)
                    {
                        card.RadarDistance = CreateText(rect, primitive);
                        card.RadarDistance.gameObject.SetActive(false);
                    }
                    break;
                case "compass":
                    if (card.RadarArrow == null) card.RadarArrow = CreateCompass(rect, primitive);
                    break;
            }
        }
        return card;
    }

    private static JsonEventUiPrimitive[] LegacyPrimitives() => new[]
    {
        new JsonEventUiPrimitive { kind = "title", x = 24f, y = 14f, width = 128f, height = 48f,
            fontSize = 28f, minFontSize = 28f, bold = true, autoSize = false, align = "left" },
        new JsonEventUiPrimitive { kind = "timer", x = 160f, y = 14f, width = 140f, height = 48f,
            fontSize = 28f, minFontSize = 28f, bold = true, autoSize = false, align = "left" },
        new JsonEventUiPrimitive { kind = "status", x = 24f, y = 67f, width = 410f, height = 44f,
            fontSize = 28f, minFontSize = 22f, autoSize = true, wrap = true, align = "left" },
        new JsonEventUiPrimitive { kind = "compass", x = 476f, y = 19f, width = 44f, height = 44f },
        new JsonEventUiPrimitive { kind = "distance", x = 443f, y = 79f, width = 110f, height = 30f,
            fontSize = 26f, minFontSize = 20f, bold = true, autoSize = true, align = "center" },
    };

    private static void Place(RectTransform rect, JsonEventUiPrimitive primitive)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(primitive.x, -primitive.y);
        rect.sizeDelta = new Vector2(primitive.width, primitive.height);
    }

    private static TMP_Text CreateText(RectTransform parent, JsonEventUiPrimitive primitive)
    {
        var value = ClientGameUiElementFactory.Create(parent, primitive.kind, typeof(CanvasRenderer),
            typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)value.transform;
        Place(rect, primitive);
        TMP_Text label = value.GetComponent<TMP_Text>();
        label.fontSize = Mathf.Clamp(primitive.fontSize, 12f, 48f);
        label.enableAutoSizing = primitive.autoSize;
        label.fontSizeMin = Mathf.Clamp(primitive.minFontSize, 12f, label.fontSize);
        label.fontSizeMax = label.fontSize;
        FontStyles style = FontStyles.Normal;
        if (primitive.bold) style |= FontStyles.Bold;
        if (primitive.italic) style |= FontStyles.Italic;
        if (primitive.underline) style |= FontStyles.Underline;
        label.fontStyle = style;
        label.color = !string.IsNullOrEmpty(primitive.color) &&
            ColorUtility.TryParseHtmlString(primitive.color, out Color textColor)
            ? textColor : Color.white;
        label.alignment = primitive.align == "center" ? TextAlignmentOptions.Center :
            primitive.align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        label.characterSpacing = Mathf.Clamp(primitive.characterSpacing, -5f, 20f);
        label.lineSpacing = Mathf.Clamp(primitive.lineSpacing, -10f, 20f);
        label.textWrappingMode = primitive.wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        return label;
    }

    private static RectTransform CreateCompass(RectTransform parent, JsonEventUiPrimitive primitive)
    {
        var value = ClientGameUiElementFactory.Create(parent, "Compass", typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        Place(rect, primitive);
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition += new Vector2(primitive.width * .5f, -primitive.height * .5f);
        Image image = value.GetComponent<Image>();
        image.sprite = GameContent.Load<Sprite>("Content/Gui/CustomGui/Hud/Primitives/meteor_arrow");
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        if (!string.IsNullOrEmpty(primitive.color) &&
            ColorUtility.TryParseHtmlString(primitive.color, out Color tint)) image.color = tint;
        image.raycastTarget = false;
        value.SetActive(false);
        return rect;
    }

    private void Update()
    {
        foreach (Card card in cards.Values) UpdateCard(card);
    }

    private void UpdateCard(Card card)
    {
        int remaining = card.HasDeadline
            ? Math.Max(0, (int)Math.Ceiling(card.LocalEndTime - Time.realtimeSinceStartupAsDouble)) : -1;
        bool hasRadarTarget = card.HasTarget && player != null;
        int distance = -1;
        bool showArrow = hasRadarTarget;
        if (hasRadarTarget)
        {
            Vector3 delta = new Vector3(card.TargetX - player.position.x, 0f, card.TargetZ - player.position.z);
            distance = Mathf.RoundToInt(delta.magnitude);
            Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
            if (card.RadarArrow != null && delta.sqrMagnitude > 1f && forward.sqrMagnitude > .01f)
            {
                float angle = Vector3.SignedAngle(forward, delta, Vector3.up);
                card.RadarArrow.localRotation = Quaternion.Euler(0f, 0f, -angle);
            }
        }
        if (card.RadarArrow != null && card.RadarArrow.gameObject.activeSelf != showArrow)
            card.RadarArrow.gameObject.SetActive(showArrow);
        if (card.RadarDistance != null && card.RadarDistance.gameObject.activeSelf != hasRadarTarget)
            card.RadarDistance.gameObject.SetActive(hasRadarTarget);
        if (card.RadarDistance != null && hasRadarTarget && distance != card.LastDistance)
            card.RadarDistance.text = $"{distance} {GameLocalization.Select("м", "m")}";
        card.LastDistance = distance;
        if (remaining == card.LastRemaining) return;
        card.LastRemaining = remaining;
        string location = !card.HasTarget && card.HasLocation
            ? $": X {card.X}, Y {card.Y}, Z {card.Z}" : string.Empty;
        if (card.TitleLabel != null) card.TitleLabel.text = $"{card.Title?.Text}{location}";
        if (card.TimerLabel != null)
            card.TimerLabel.text = card.HasDeadline ? $"{remaining / 60:00}:{remaining % 60:00}" : string.Empty;
        if (card.Status != null) card.Status.text = card.Description?.Text ?? string.Empty;
    }

    private void RefreshLanguage()
    {
        foreach (Card card in cards.Values)
        {
            card.LastRemaining = int.MinValue;
            card.LastDistance = int.MinValue;
            UpdateCard(card);
        }
    }

    private void Clear()
    {
        foreach (Card card in cards.Values)
        {
            card.Root.SetActive(false);
            Destroy(card.Root);
        }
        cards.Clear();
        if (lane != null) lane.GetComponent<HudLaneLayout>().MarkDirty();
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        Clear();
    }
}
#endif
