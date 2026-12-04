using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public static class MinecraftButtonFactory
{
    private const string HotkeyLabelName = "HotkeyLabel";
    private static readonly List<RectTransform> hotkeyLabels = new List<RectTransform>();
    private static bool touchMode;
    public static event Action PlatformModeChanged;

    public static bool MatchesPlatform(string platformOnly) =>
        string.IsNullOrEmpty(platformOnly) ||
        (platformOnly == "mobile" ? touchMode : platformOnly == "desktop" && !touchMode);

    public static void SetTouchMode(bool enabled)
    {
        if (touchMode == enabled) return;
        touchMode = enabled;
        for (int index = hotkeyLabels.Count - 1; index >= 0; index--)
        {
            RectTransform rect = hotkeyLabels[index];
            if (rect == null) { hotkeyLabels.RemoveAt(index); continue; }
            TMP_Text label = rect.Find("Glyph")?.GetComponent<TMP_Text>();
            rect.gameObject.SetActive(label != null && !string.IsNullOrWhiteSpace(label.text) && !touchMode);
        }
        PlatformModeChanged?.Invoke();
    }

    public static void SetHotkeyLabel(Button button, ServerUiHotkeyHint hint)
    {
        if (button == null) return;
        if (hint == null || string.IsNullOrWhiteSpace(hint.Text) || !MatchesPlatform(hint.PlatformOnly))
        { SetHotkeyLabel(button, string.Empty, false); return; }
        SetHotkeyLabel(button, hint.Text, false);
        RectTransform rect = button.transform.Find(HotkeyLabelName) as RectTransform;
        if (rect == null) return;
        rect.anchorMin = rect.anchorMax = Anchor(hint.Anchor);
        rect.pivot = Anchor(hint.Pivot);
        rect.anchoredPosition = new Vector2(hint.X, hint.Y);
        rect.sizeDelta = new Vector2(hint.Width, hint.Height);
        Image border = rect.GetComponent<Image>();
        if (border != null && ColorUtility.TryParseHtmlString(hint.BorderColor, out Color borderColor))
            border.color = borderColor;
        RectTransform fill = rect.Find("Fill") as RectTransform;
        if (fill != null)
        {
            Stretch(fill, hint.BorderWidth);
            Image background = fill.GetComponent<Image>();
            if (background != null && ColorUtility.TryParseHtmlString(hint.BackgroundColor, out Color fillColor))
                background.color = fillColor;
        }
        RectTransform glyph = rect.Find("Glyph") as RectTransform;
        if (glyph == null) return;
        Stretch(glyph, hint.Padding);
        TMP_Text label = glyph.GetComponent<TMP_Text>();
        if (hint.FontRole == "body") MinecraftTypography.ApplyBody(label);
        else if (hint.FontRole == "emphasis") MinecraftTypography.ApplyEmphasis(label);
        else MinecraftTypography.ApplyStrong(label);
        label.fontSize = hint.FontSize;
        label.enableAutoSizing = hint.AutoSize;
        label.fontSizeMin = hint.MinFontSize;
        label.fontSizeMax = hint.FontSize;
        label.fontStyle = hint.FontStyle == "bold" ? FontStyles.Bold :
            hint.FontStyle == "italic" ? FontStyles.Italic : FontStyles.Normal;
        label.alignment = hint.Align == "left" ? TextAlignmentOptions.MidlineLeft :
            hint.Align == "right" ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center;
        if (ColorUtility.TryParseHtmlString(hint.TextColor, out Color textColor)) label.color = textColor;
    }

    private static Vector2 Anchor(string value) => value switch
    {
        "top_left" => new Vector2(0f, 1f), "top_center" => new Vector2(.5f, 1f),
        "top_right" => Vector2.one, "center_left" => new Vector2(0f, .5f),
        "center_right" => new Vector2(1f, .5f), "bottom_left" => Vector2.zero,
        "bottom_center" => new Vector2(.5f, 0f), "bottom_right" => new Vector2(1f, 0f),
        _ => new Vector2(.5f, .5f),
    };

    public static Button Create(Transform parent, string name, UnityAction onClick,
        string text = "Кнопка", Sprite icon = null, Vector2? size = null)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        Button hostedButton = CreateHostedButton(parent, name, onClick, text, icon, size);
        return hostedButton ?? throw new InvalidOperationException(
            "Minecraft buttons must be created inside a Game.UI layer");
    }

    private static Button CreateHostedButton(Transform parent, string name, UnityAction onClick,
        string text, Sprite icon, Vector2? size)
    {
        if (parent is not RectTransform rectParent) return null;
        ClientGameUiService ui = parent.GetComponentInParent<ClientGameUiService>();
        if (ui?.Root is not IUguiClientGameUiContainer uiRoot ||
            (rectParent != uiRoot.RectTransform && !rectParent.IsChildOf(uiRoot.RectTransform))) return null;
        Action callback = onClick == null ? null : () =>
        {
            MinecraftSoundEffects.PlayUiClick();
            onClick();
        };
        IClientGameUiButton handle = ui.CreateButton(new UguiClientGameUiContainer(rectParent),
            name, string.Empty, callback, new ClientGameUiButtonOptions
            {
                OmitLabel = true,
                AnchorMin = new Vector2(.5f, .5f),
                AnchorMax = new Vector2(.5f, .5f),
                Pivot = new Vector2(.5f, .5f),
                Size = size ?? new Vector2(240f, 75f),
                FontSize = 40f,
                BackgroundColor = Color.white,
                TextColor = Color.white
            });
        Button button = ((IUguiClientGameUiButton)handle).NativeButton;
        RectTransform rect = (RectTransform)button.transform;
        MinecraftGuiTheme.ApplyButton(button);
        if (icon != null) CreateIcon(rect, icon);
        else if (!string.IsNullOrEmpty(text)) CreateText(rect, text);
        return button;
    }

    public static void SetHotkeyLabel(Button button, string hotkey, bool rightCorner)
    {
        if (button == null) return;
        Transform existing = button.transform.Find(HotkeyLabelName);
        if (string.IsNullOrWhiteSpace(hotkey))
        {
            if (existing != null)
            {
                TMP_Text existingLabel = existing.Find("Glyph")?.GetComponent<TMP_Text>();
                if (existingLabel != null) existingLabel.text = string.Empty;
                existing.gameObject.SetActive(false);
            }
            return;
        }

        RectTransform rect;
        TMP_Text label;
        if (existing == null)
        {
            rect = CreateSharedHotkeyHint(button, hotkey);
            if (rect != null)
            {
                label = rect.Find("Glyph")?.GetComponent<TMP_Text>();
                if (label == null) { UnityEngine.Object.Destroy(rect.gameObject); rect = null; }
            }
            else label = null;
            if (rect == null)
            {
            var child = ClientGameUiElementFactory.Create(button.transform, HotkeyLabelName, typeof(CanvasRenderer), typeof(Image));
            rect = (RectTransform)child.transform;
            Image border = child.GetComponent<Image>();
            border.color = new Color32(226, 213, 171, 255);
            border.raycastTarget = false;

            var fillObject = ClientGameUiElementFactory.Create(rect, "Fill", typeof(CanvasRenderer), typeof(Image));
            RectTransform fill = (RectTransform)fillObject.transform;
            Stretch(fill, 3f);
            Image background = fillObject.GetComponent<Image>();
            background.color = new Color32(25, 27, 34, 250);
            background.raycastTarget = false;

            var glyphObject = ClientGameUiElementFactory.Create(rect, "Glyph", typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            RectTransform glyph = (RectTransform)glyphObject.transform;
            Stretch(glyph, 2f);
            label = glyphObject.GetComponent<TMP_Text>();
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 40f;
            MinecraftTypography.ApplyStrong(label);
            label.color = Color.white;
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = 40f;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            }
        }
        else
        {
            rect = (RectTransform)existing;
            label = existing.Find("Glyph").GetComponent<TMP_Text>();
        }

        if (!hotkeyLabels.Contains(rect)) hotkeyLabels.Add(rect);

        Vector2 corner = rightCorner ? new Vector2(1f, 0f) : Vector2.zero;
        rect.anchorMin = rect.anchorMax = corner;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = rightCorner ? new Vector2(-12f, 12f) : new Vector2(12f, 12f);
        rect.sizeDelta = new Vector2(52f, 52f);
        label.text = hotkey;
        rect.gameObject.SetActive(!touchMode);
    }

    private static RectTransform CreateSharedHotkeyHint(Button button, string hotkey)
    {
        ClientGameUiService ui = button.GetComponentInParent<ClientGameUiService>();
        if (ui == null || button.transform is not RectTransform parent) return null;
        try
        {
            IClientGameUiPrimitive hint = ui.CreatePrimitive(new UguiClientGameUiContainer(parent),
                new ClientGameUiPrimitiveOptions
                {
                    Id = HotkeyLabelName, Kind = "hotkey_hint", Text = hotkey,
                    Size = new Vector2(52f, 52f), FontSize = 40f,
                    Color = new Color32(226, 213, 171, 255), Background = new Color32(25, 27, 34, 250),
                    Visible = !touchMode
                });
            return hint.Root.transform as RectTransform;
        }
        catch (ArgumentException) { return null; }
    }

    private static void CreateText(Transform parent, string text)
    {
        var child = ClientGameUiElementFactory.Create(parent, "Text", typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)child.transform;
        Stretch(rect, 14f);
        TMP_Text label = child.GetComponent<TMP_Text>();
        label.text = text;
        LocalizedLabel.Bind(label, text);
        MinecraftTypography.ApplyEmphasis(label);
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 40f;
        label.color = Color.white;
        label.raycastTarget = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = 24f;
        label.fontSizeMax = 44f;
        label.textWrappingMode = TextWrappingModes.NoWrap;
    }

    private static void CreateIcon(Transform parent, Sprite icon)
    {
        var child = ClientGameUiElementFactory.Create(parent, "Icon", typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(48f, 48f);
        Image image = child.GetComponent<Image>();
        image.sprite = icon;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * inset;
        rect.offsetMax = Vector2.one * -inset;
    }
}
