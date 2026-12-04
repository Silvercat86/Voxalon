using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Confirmed death/respawn presentation. The server remains the source of life state.</summary>
public sealed class DeathRespawnView : MonoBehaviour
{
    private PlayerHealthController health;
    private UiInputCoordinator inputCoordinator;
    private GameObject overlay;
    private IClientGameUiLayer deathLayer;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private TMP_Text status;
    private float diedAt;

    public void Initialize(PlayerHealthController source, UiInputCoordinator coordinator)
    {
        if (health != null) return;
        health = source ?? throw new ArgumentNullException(nameof(source));
        inputCoordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        Build();
        bindings.Bind(() => health.DeathStateChanged += OnDeathStateChanged,
            () => health.DeathStateChanged -= OnDeathStateChanged);
        overlay.SetActive(health.IsDead);
        inputCoordinator.Refresh();
    }

    private void Update()
    {
        if (overlay == null || !overlay.activeSelf) return;
        float remaining = Mathf.Max(0f, 3f - (Time.unscaledTime - diedAt));
        status.text = remaining > 0f
            ? GameLocalization.Select($"Возрождение через ~{Mathf.CeilToInt(remaining)}…",
                $"Respawning in ~{Mathf.CeilToInt(remaining)}…")
            : GameLocalization.Text("Ожидаем подтверждение возрождения от сервера…");
    }

    private void OnDeathStateChanged(bool dead)
    {
        inputCoordinator.Refresh();
        if (!dead) { overlay.SetActive(false); return; }
        diedAt = Time.unscaledTime;
        overlay.SetActive(true);
    }

    private void Build()
    {
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(transform);
        deathLayer = ui.CreateLayerHandle("RuntimeDeathUI", 450);
        GameObject canvasObject = ((IUguiClientGameUiContainer)deathLayer.Root).RectTransform.gameObject;
        overlay = CreatePanel(canvasObject.transform, "DeathOverlay", new Color(.12f, 0f, 0f, .8f));
        RectTransform root = (RectTransform)overlay.transform;
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
        TMP_Text title = CreateText(root, "Title", 52f);
        LocalizedLabel.Bind(title, "Вы погибли");
        MinecraftTypography.ApplyStrong(title);
        title.rectTransform.anchoredPosition = new Vector2(0f, 100f);
        status = CreateText(root, "Status", 28f);
        status.rectTransform.anchoredPosition = new Vector2(0f, 25f);
        TMP_Text consequence = CreateText(root, "Consequence", 24f);
        LocalizedLabel.Bind(consequence,
            "Инвентарь выпал там, где вы погибли. Вернитесь за предметами после возрождения.");
        consequence.rectTransform.anchoredPosition = new Vector2(0f, -48f);
        overlay.SetActive(false);
    }

    private static GameObject CreatePanel(Transform parent, string name, Color color)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        value.GetComponent<Image>().color = color; return value;
    }

    private static TMP_Text CreateText(Transform parent, string name, float fontSize)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(.5f, .5f);
        text.rectTransform.sizeDelta = new Vector2(1400f, 65f);
        text.fontSize = fontSize; text.alignment = TextAlignmentOptions.Center; text.color = Color.white; text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    private void OnDestroy()
    {
        bindings.Dispose();
        deathLayer?.Dispose();
    }
}
