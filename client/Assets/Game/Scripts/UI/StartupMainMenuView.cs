using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Local, non-server-controlled entry screen shown before a gameplay runtime exists.</summary>
public sealed class StartupMainMenuView : MonoBehaviour, IAppScreen
{
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private static readonly Vector2 MainButtonSize = new Vector2(650f, 129.6f);
    private static readonly Vector2 LanguageButtonSize = new Vector2(129.6f, 97.2f);
    private const float MainButtonStride = 151.2f;
    public string ScreenId => "main-menu";
    public GameObject Root => root;

    private GameObject root;
    private Texture2D generatedBackground;
    private Button russianLanguageButton;
    private Button englishLanguageButton;
    private Button playButton;
    private TMP_Text playLabel;
    private TMP_Text serverMessage;
    private Button retryButton;
    private Action retryServerRequest;
    private string serverMessageKey;
    private bool serverMessageIsError;
    private bool localProductEntry;
    public bool PlayAvailable => playButton != null && playButton.interactable;

    public void Initialize(AppScreenHost host, Action startOffline, Action showOnline, Action showSettings, Action showAccount,
        bool publicWebGlEntry = false, bool localProductEntry = false, string productTitle = null,
        Action showProductCatalog = null)
    {
        if (root != null) return;
        if (host == null) throw new ArgumentNullException(nameof(host));
        this.localProductEntry = localProductEntry;
        root = CreatePanel(host.SystemLayer, "MainMenu", new Color(.055f, .075f, .105f, 1f));
        Stretch((RectTransform)root.transform);
        CreateOreBackground(root.transform);

        CreateTitle(root.transform, publicWebGlEntry, productTitle);
        if (!publicWebGlEntry && !localProductEntry)
        {
            TMP_Text subtitle = CreateText(root.transform, "Subtitle", 23f, TextAlignmentOptions.Center);
            Place(subtitle.rectTransform, new Vector2(0f, 258f), new Vector2(760f, 46f));
            LocalizedLabel.Bind(subtitle, "Выберите режим игры");
        }

        if (localProductEntry)
        {
            playButton = AddButton("Play", "ИГРАТЬ", 125f, startOffline, true);
            AddButton("Settings", "Настройки", 125f - MainButtonStride, showSettings, true);
        }
        else if (publicWebGlEntry)
        {
            playButton = AddButton("Play", "ИГРАТЬ", 125f, showOnline, false);
            AddButton("Account", "Аккаунт", 125f - MainButtonStride, showAccount, true);
            AddButton("Settings", "Настройки", 125f - MainButtonStride * 2f, showSettings, true);
        }
        else
        {
            AddButton("Offline", "Оффлайн", 158.2f, startOffline, true);
            playButton = AddButton("Online", "Онлайн", 158.2f - MainButtonStride, showOnline, false);
            AddButton("Account", "Аккаунт", 158.2f - MainButtonStride * 2f, showAccount, true);
            AddButton("Settings", "Настройки", 158.2f - MainButtonStride * 3f, showSettings, true);
        }
        if (showProductCatalog != null)
        {
            Button productsButton = MinecraftButtonFactory.Create(root.transform, "SelectGameProduct",
                () => showProductCatalog(), GameLocalization.Text("Игры"), null, new Vector2(300f, 76f));
            Place(productsButton.GetComponent<RectTransform>(), new Vector2(650f, -370f),
                new Vector2(300f, 76f));
        }
        MinecraftGuiTheme.ApplyDisabledButtonSurface(playButton);
        playLabel = playButton.GetComponentInChildren<TMP_Text>();
        SetPlayAvailable(localProductEntry);
        serverMessage = CreateText(root.transform, "ServerMessage", 31f, TextAlignmentOptions.Center);
        Place(serverMessage.rectTransform, new Vector2(0f, publicWebGlEntry ? -310f : -414f),
            new Vector2(900f, 80f));
        retryButton = MinecraftButtonFactory.Create(root.transform, "RetryServerDirectory",
            () => retryServerRequest?.Invoke(), "Попробовать снова", null, new Vector2(400f, 74f));
        Place((RectTransform)retryButton.transform, new Vector2(0f, publicWebGlEntry ? -426f : -500f),
            new Vector2(400f, 74f));
        retryButton.gameObject.SetActive(false);
        SetServerLoading();
        BuildLanguageSelector();
        bindings.Bind(() => GameLocalization.Changed += RefreshLanguageSelector,
            () => GameLocalization.Changed -= RefreshLanguageSelector);
        RefreshLanguageSelector();
        host.Register(this);
    }

    private void BuildLanguageSelector()
    {
        russianLanguageButton = CreateLanguageButton("LanguageRU", "RU", "ru");
        englishLanguageButton = CreateLanguageButton("LanguageEN", "EN", "en");
        PlaceTopRight((RectTransform)russianLanguageButton.transform,
            new Vector2(-28f - LanguageButtonSize.x - 12f, -28f), LanguageButtonSize);
        PlaceTopRight((RectTransform)englishLanguageButton.transform, new Vector2(-28f, -28f),
            LanguageButtonSize);
    }

    private Button CreateLanguageButton(string objectName, string label, string language)
    {
        Button button = MinecraftButtonFactory.Create(root.transform, objectName,
            () => SelectLanguage(language), label, null, LanguageButtonSize);
        TMP_Text languageLabel = button.GetComponentInChildren<TMP_Text>();
        languageLabel.fontSize = 60f;
        languageLabel.fontSizeMin = 36f;
        languageLabel.fontSizeMax = 66f;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color32(235, 235, 235, 255);
        colors.pressedColor = new Color32(200, 200, 200, 255);
        colors.disabledColor = new Color32(255, 205, 82, 255);
        button.colors = colors;
        return button;
    }

    private static void SelectLanguage(string language)
    {
        GameLocalization.SetLanguage(language);
    }

    private void RefreshLanguageSelector()
    {
        bool russianSelected = GameLocalization.Language == "ru";
        if (russianLanguageButton != null) russianLanguageButton.interactable = !russianSelected;
        if (englishLanguageButton != null) englishLanguageButton.interactable = russianSelected;
        if (serverMessage != null)
            serverMessage.text = GameLocalization.Text(serverMessageKey);
    }

    public void SetServerLoading()
    {
        retryServerRequest = null;
        if (retryButton != null) retryButton.gameObject.SetActive(false);
        SetServerMessage(localProductEntry ? string.Empty : "Загружаем список серверов…", false);
    }

    public void SetServerError(string key, Action retry = null)
    {
        SetServerMessage(key, !string.IsNullOrEmpty(key));
        retryServerRequest = retry;
        if (retryButton != null)
            retryButton.gameObject.SetActive(!string.IsNullOrEmpty(key) && retry != null);
    }

    private void SetServerMessage(string key, bool isError)
    {
        serverMessageKey = key ?? string.Empty;
        serverMessageIsError = isError;
        if (serverMessage == null) return;
        serverMessage.text = GameLocalization.Text(serverMessageKey);
        serverMessage.color = serverMessageIsError
            ? new Color(.98f, .64f, .55f, 1f)
            : new Color(.9f, .94f, 1f, 1f);
    }

    public void SetPlayAvailable(bool available)
    {
        if (playButton != null)
        {
            playButton.interactable = available;
            Image surface = playButton.GetComponent<Image>();
            if (available) MinecraftGuiTheme.ApplyButtonSurface(surface);
            else MinecraftGuiTheme.ApplyPressedButtonSurface(surface);
        }
        if (playLabel != null)
            playLabel.color = available ? Color.white : new Color(.62f, .62f, .62f, 1f);
    }

    private Button AddButton(string name, string label, float y, Action action, bool interactable)
    {
        Button button = MinecraftButtonFactory.Create(root.transform, name, () => action?.Invoke(), label,
            null, MainButtonSize);
        Place((RectTransform)button.transform, new Vector2(0f, y), MainButtonSize);
        button.interactable = interactable;
        return button;
    }

    private static GameObject CreatePanel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        value.GetComponent<Image>().color = color;
        return value;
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

    private void OnDestroy()
    {
        bindings.Dispose();
        if (generatedBackground != null) Destroy(generatedBackground);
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

    private static void CreateTitle(Transform parent, bool publicWebGlEntry, string productTitle)
    {
        if (!string.IsNullOrWhiteSpace(productTitle))
        {
            TMP_Text modeTitle = CreateText(parent, "Title", 62f, TextAlignmentOptions.Center);
            Place(modeTitle.rectTransform, new Vector2(0f, publicWebGlEntry ? 315f : 390f),
                new Vector2(MainButtonSize.x, 100f));
            modeTitle.text = productTitle;
            MinecraftTypography.ApplyAccent(modeTitle);
            return;
        }
        Texture2D logo = GameContent.Load<Texture2D>("Content/Gui/CustomGui/voxalon_logo");
        if (logo == null)
        {
            Debug.LogWarning("Main menu logo is missing: Content/Gui/CustomGui/voxalon_logo");
            TMP_Text fallback = CreateText(parent, "Title", 62f, TextAlignmentOptions.Center);
            Place(fallback.rectTransform, new Vector2(0f, publicWebGlEntry ? 315f : 390f),
                new Vector2(MainButtonSize.x, 90f));
            fallback.text = "VOXALON";
            MinecraftTypography.ApplyAccent(fallback);
            return;
        }

        logo.filterMode = FilterMode.Point;
        logo.wrapMode = TextureWrapMode.Clamp;
        var title = ClientGameUiElementFactory.Create(parent, "Title", typeof(CanvasRenderer), typeof(RawImage));
        Place((RectTransform)title.transform, new Vector2(0f, publicWebGlEntry ? 315f : 390f),
            new Vector2(MainButtonSize.x, 147f));
        RawImage image = title.GetComponent<RawImage>();
        image.texture = logo;
        image.raycastTarget = false;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void PlaceTopRight(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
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

internal static class MainMenuOreBackgroundBuilder
{
    private const int Columns = 32;
    private const int Rows = 18;
    private const int TileSize = 32;
    private const string BlockTextureRoot = "Content/Textures/Block/";

    private sealed class TilePixels
    {
        public readonly Color32[] Pixels;
        public readonly int Width;
        public readonly int Height;

        public TilePixels(Texture2D texture)
        {
            Pixels = texture.GetPixels32();
            Width = texture.width;
            Height = texture.height;
        }
    }

    public static Texture2D Build()
    {
        TilePixels stone = Load("stone");
        if (stone == null) return null;

        var oreTextures = new[] { stone, Load("coal_ore"), Load("iron_ore"), Load("gold_ore"), Load("diamond_ore") };
        var rockTextures = new[] { stone, Load("cobblestone"), Load("gravel") };
        TilePixels bedrock = Load("bedrock");
        var random = new System.Random();
        var oreByTile = new byte[Columns, Rows];
        var rockByTile = new byte[Columns, Rows];
        PlaceRockPatches(rockByTile, rockTextures, random);
        PlaceVeins(oreByTile, oreTextures, random);

        int width = Columns * TileSize;
        int height = Rows * TileSize;
        var pixels = new Color32[width * height];
        for (int tileY = 0; tileY < Rows; tileY++)
        for (int tileX = 0; tileX < Columns; tileX++)
        {
            byte ore = oreByTile[tileX, tileY];
            TilePixels source = ore == 0 ? rockTextures[rockByTile[tileX, tileY]] : oreTextures[ore];
            if (bedrock != null && (tileY == 0 || tileY == 1 && random.NextDouble() < .7 ||
                                    tileY == 2 && random.NextDouble() < .2))
                source = bedrock;
            bool flipX = random.Next(2) == 0;
            bool flipY = random.Next(2) == 0;
            float edgeDistance = Mathf.Abs((tileX + .5f) / Columns * 2f - 1f);
            float brightness = .62f + .28f * edgeDistance;
            CopyTile(source, pixels, width, tileX, tileY, flipX, flipY, brightness);
        }

        var result = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "Procedural Main Menu Stone And Ores",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        result.SetPixels32(pixels);
        result.Apply(false, true);
        return result;
    }

    private static TilePixels Load(string key)
    {
        Texture2D texture = GameContent.Load<Texture2D>(BlockTextureRoot + key);
        if (texture == null)
        {
            Debug.LogWarning("Main menu block texture is missing: " + key);
            return null;
        }
        try { return new TilePixels(texture); }
        catch (UnityException exception)
        {
            Debug.LogWarning("Main menu block texture is not readable: " + key + " (" + exception.Message + ")");
            return null;
        }
    }

    private static void PlaceVeins(byte[,] tiles, TilePixels[] oreTextures, System.Random random)
    {
        int[] counts = { 0, 7, 6, 4, 3 };
        for (byte ore = 1; ore < oreTextures.Length; ore++)
        {
            if (oreTextures[ore] == null) continue;
            for (int vein = 0; vein < counts[ore]; vein++)
            {
                int x = random.Next(2) == 0 ? random.Next(1, 10) : random.Next(22, Columns - 1);
                int y = random.Next(2, Rows - 1);
                int radiusX = random.Next(1, ore == 4 ? 2 : 3);
                int radiusY = random.Next(1, ore == 4 ? 2 : 3);
                for (int dy = -radiusY; dy <= radiusY; dy++)
                for (int dx = -radiusX; dx <= radiusX; dx++)
                    if ((float)(dx * dx) / (radiusX * radiusX) + (float)(dy * dy) / (radiusY * radiusY) <
                        .8f + (float)random.NextDouble() * .65f)
                        PlaceOre(tiles, x + dx, y + dy, ore);
            }
        }
    }

    private static void PlaceRockPatches(byte[,] tiles, TilePixels[] rockTextures, System.Random random)
    {
        for (byte rock = 1; rock < rockTextures.Length; rock++)
        {
            if (rockTextures[rock] == null) continue;
            for (int patch = 0; patch < 3; patch++)
            {
                int x = random.Next(2) == 0 ? random.Next(1, 10) : random.Next(22, Columns - 1);
                int y = random.Next(3, Rows - 2);
                int radiusX = random.Next(2, 4);
                int radiusY = random.Next(1, 3);
                for (int dy = -radiusY; dy <= radiusY; dy++)
                for (int dx = -radiusX; dx <= radiusX; dx++)
                {
                    int tileX = x + dx;
                    int tileY = y + dy;
                    if (tileX < 0 || tileX >= Columns || tileY < 2 || tileY >= Rows ||
                        tileX >= 11 && tileX <= 20) continue;
                    if ((float)(dx * dx) / (radiusX * radiusX) + (float)(dy * dy) / (radiusY * radiusY) <
                        .75f + (float)random.NextDouble() * .5f)
                        tiles[tileX, tileY] = rock;
                }
            }
        }
    }

    private static void PlaceOre(byte[,] tiles, int x, int y, byte ore)
    {
        if (x >= 0 && x < Columns && y >= 2 && y < Rows && (x < 11 || x > 20) && tiles[x, y] == 0)
            tiles[x, y] = ore;
    }

    private static void CopyTile(TilePixels source, Color32[] destination, int width, int tileX, int tileY,
        bool flipX, bool flipY, float brightness)
    {
        for (int y = 0; y < TileSize; y++)
        for (int x = 0; x < TileSize; x++)
        {
            int sampleX = (flipX ? TileSize - 1 - x : x) * source.Width / TileSize;
            int sampleY = (flipY ? TileSize - 1 - y : y) * source.Height / TileSize;
            Color32 color = source.Pixels[sampleY * source.Width + sampleX];
            destination[(tileY * TileSize + y) * width + tileX * TileSize + x] = new Color32(
                (byte)(color.r * brightness), (byte)(color.g * brightness), (byte)(color.b * brightness), 255);
        }
    }
}
