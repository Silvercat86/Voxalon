using UnityEngine;

/// <summary>Product display content rendered through the shared world-space UI service.</summary>
public sealed class MineDisplay : MonoBehaviour
{
    private ClientGameUiBindingScope bindings;
    private MineGenerator mine;
    private IClientGameUiWorldLayer layer;
    private IClientGameUiText nameText;
    private IClientGameUiText levelText;
    private IClientGameUiText timerText;

    public void Bind(MineGenerator source)
    {
        mine = source != null ? source : throw new System.ArgumentNullException(nameof(source));
        if (layer == null) Build();
        UpdateText();
    }

    private void OnEnable()
    {
        bindings = new ClientGameUiBindingScope();
        bindings.Bind(() => GameLocalization.Changed += UpdateText,
            () => GameLocalization.Changed -= UpdateText);
    }

    private void OnDisable()
    {
        bindings?.Dispose();
        bindings = null;
    }

    private void Build()
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.InitializeWorld(transform);
        layer = ui.CreateWorldLayer(transform, "MineDisplay", 100f);
        RectTransform root = layer.Root;
        root.sizeDelta = new Vector2(260f, 180f);
        root.localPosition = new Vector3(0f, 2.5f, 0f);
        root.localScale = Vector3.one * .01f;

        ui.CreatePanel(new UguiClientGameUiContainer(root), "Background",
            new ClientGameUiPanelOptions
            {
                AnchorMin = Vector2.zero,
                AnchorMax = Vector2.one,
                Pivot = new Vector2(.5f, .5f),
                Size = Vector2.zero,
                Color = new Color(.08f, .08f, .08f, .8f),
                RaycastTarget = false
            });
        nameText = CreateLine(ui, root, "Name", 50f, 28f);
        levelText = CreateLine(ui, root, "Level", 0f, 22f);
        timerText = CreateLine(ui, root, "Timer", -45f, 19f);
    }

    private static IClientGameUiText CreateLine(ClientGameUiService ui, RectTransform root,
        string id, float y, float fontSize) => ui.CreateText(new UguiClientGameUiContainer(root), id,
        string.Empty, new ClientGameUiTextOptions
        {
            AnchorMin = new Vector2(.5f, .5f),
            AnchorMax = new Vector2(.5f, .5f),
            Pivot = new Vector2(.5f, .5f),
            AnchoredPosition = new Vector2(0f, y),
            Size = new Vector2(240f, 44f),
            FontSize = fontSize,
            Color = Color.white,
            Alignment = ClientGameUiTextAlignment.Center,
            RaycastTarget = false
        });

    private void Update() => UpdateTimer();

    private void UpdateText()
    {
        if (mine == null) return;
        nameText.Text = GameLocalization.Text(mine.mineName);
        levelText.Text = GameLocalization.Text("Уровень: ") + mine.Level;
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (mine == null || timerText == null) return;
        int seconds = Mathf.CeilToInt(mine.TimeToNextUpdate);
        string unit = GameLocalization.Language == "ru" ? " с" : " s";
        timerText.Text = GameLocalization.Text("Обновление: ") + seconds + unit;
    }

    private void OnDestroy()
    {
        bindings?.Dispose();
        layer?.Dispose();
        layer = null;
    }
}
