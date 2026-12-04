using UnityEngine;
using UnityEngine.UI;

public sealed class PlayerPresentation : MonoBehaviour
{
    private AudioSource blockAudio, painAudio;
    private MinecraftHealthHud healthHud;
    private Inventory inventory;
    private ClientGameUiBindingScope bindings;

    public void Initialize(AudioSource blocks, AudioSource pain, Inventory sourceInventory)
    {
        blockAudio = blocks != null ? blocks : gameObject.AddComponent<AudioSource>();
        painAudio = pain != null ? pain : gameObject.AddComponent<AudioSource>();
        ConfigureEffectsSource(blockAudio);
        ConfigureEffectsSource(painAudio);
        bindings?.Dispose();
        bindings = new ClientGameUiBindingScope();
        inventory = sourceInventory;
        healthHud?.Dispose();
        healthHud = new MinecraftHealthHud(transform);
        if (!healthHud.Initialize()) healthHud = null;
        if (inventory != null)
        {
            bindings.Bind(() => inventory.ArmorChanged += ShowArmor,
                () => inventory.ArmorChanged -= ShowArmor);
            ShowArmor(inventory.currentarmor);
        }
    }

    public void PlayBlockSound(Items block) => MinecraftSoundEffects.PlayPlace(blockAudio, block);
    public void PlayBlockBreakSound(Items block) => MinecraftSoundEffects.PlayBreak(blockAudio, block);
    public void PlayBlockHitSound(Items block) => MinecraftSoundEffects.PlayBlockHit(blockAudio, block);
    public void PlayStep(Items ground) => MinecraftSoundEffects.PlayStep(blockAudio, ground);
    public void PlayJump(Items ground) => MinecraftSoundEffects.PlayJump(blockAudio, ground);
    public void PlaySwing() => MinecraftSoundEffects.PlaySwing(blockAudio);
    public void PlayHit() => MinecraftSoundEffects.PlayHit(blockAudio);
    public void PlayChest() => MinecraftSoundEffects.PlayChest(blockAudio);
    public void PlayDoor(bool opening) => MinecraftSoundEffects.PlayDoor(blockAudio, opening);
    public void PlayPain() => MinecraftSoundEffects.PlayPain(painAudio);
    public void PlayDeath() => MinecraftSoundEffects.PlayDeath(painAudio);
    public void PlayPickup() => MinecraftSoundEffects.PlayPickup(blockAudio);

    private static void ConfigureEffectsSource(AudioSource source)
    {
        source.Stop();
        source.clip = null;
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
    }
    public void ShowHealth(int current, int maximum)
    {
        healthHud?.Show(current, maximum);
    }
    public void ShowArmor(int current) => healthHud?.ShowArmor(current, 20);
    public void ShowSaturation(float current, float maximum) => healthHud?.ShowSaturation(current, maximum);
    public void SetSurvivalHudVisible(bool visible) => healthHud?.SetVisible(visible);

    private void OnDestroy()
    {
        bindings?.Dispose();
        healthHud?.Dispose();
    }
}

public sealed class MinecraftHealthHud
{
    private const float HeartSize = 54f;
    private const float HeartStep = 60f;
    private const int SortingOrder = 110;
    private Sprite emptySprite, fullSprite, halfSprite;
    private Sprite emptyArmorSprite, fullArmorSprite, halfArmorSprite;
    private Sprite emptyHungerSprite, fullHungerSprite;
    private Image[] hearts = System.Array.Empty<Image>();
    private Image[] halfHeartOverlays = System.Array.Empty<Image>();
    private Image[] armor = System.Array.Empty<Image>();
    private Image[] hunger = System.Array.Empty<Image>();
    private bool initialized;
    private readonly Transform owner;
    private GameObject canvasObject;
    private IClientGameUiLayer statusLayer;
    public void SetVisible(bool visible)
    {
        if (canvasObject != null) canvasObject.SetActive(visible);
    }
    private RectTransform healthRoot;
    private RectTransform armorRoot;
    private RectTransform hungerRoot;

    public MinecraftHealthHud(Transform ownerTransform) => owner = ownerTransform;

    public bool Initialize()
    {
        if (initialized) return true;
        if (!MinecraftGuiTheme.TryGetHeartSprites(out emptySprite, out fullSprite, out halfSprite)) return false;
        MinecraftGuiTheme.TryGetArmorSprites(out emptyArmorSprite, out fullArmorSprite, out halfArmorSprite);
        MinecraftGuiTheme.TryGetHungerSprites(out emptyHungerSprite, out fullHungerSprite);

        ClientGameUiService ui = owner.GetComponent<ClientGameUiService>();
        if (ui == null) ui = owner.gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(owner);
        statusLayer = ui.CreateLayerHandle("RuntimePlayerStatusUI", SortingOrder);
        canvasObject = ((IUguiClientGameUiContainer)statusLayer.Root).RectTransform.gameObject;
        canvasObject.layer = UiLayer();

        healthRoot = CreateRow(canvasObject.transform, "Health HUD", new Vector2(24f, -24f));
        armorRoot = CreateRow(canvasObject.transform, "Armor HUD", new Vector2(24f, -HeartStep - 24f));
        hungerRoot = CreateRow(canvasObject.transform, "Hunger HUD", new Vector2(24f, -HeartStep * 2f - 24f));
        initialized = true;
        return true;
    }

    public void Show(int current, int maximum)
    {
        if (!initialized && !Initialize()) return;
        int heartCount = Mathf.Max(1, Mathf.CeilToInt(maximum / 2f));
        EnsureHeartCount(heartCount);
        int clamped = Mathf.Clamp(current, 0, maximum);
        for (int index = 0; index < hearts.Length; index++)
        {
            int heartHealth = clamped - index * 2;
            bool half = heartHealth == 1;
            hearts[index].sprite = heartHealth >= 2 ? fullSprite : emptySprite;
            halfHeartOverlays[index].enabled = half;
        }
        ResizeRow(healthRoot, heartCount);
    }

    public void ShowArmor(int current, int maximum)
    {
        if (!initialized && !Initialize()) return;
        if (emptyArmorSprite == null || fullArmorSprite == null || halfArmorSprite == null) return;
        int iconCount = Mathf.Max(1, Mathf.CeilToInt(maximum / 2f));
        EnsureArmorCount(iconCount);
        int clamped = Mathf.Clamp(current, 0, maximum);
        for (int index = 0; index < armor.Length; index++)
        {
            int armorPoints = clamped - index * 2;
            armor[index].sprite = armorPoints >= 2 ? fullArmorSprite : armorPoints == 1 ? halfArmorSprite : emptyArmorSprite;
        }
        ResizeRow(armorRoot, iconCount);
    }

    public void ShowSaturation(float current, float maximum)
    {
        if (!initialized && !Initialize()) return;
        if (emptyHungerSprite == null || fullHungerSprite == null) return;
        int iconCount = Mathf.Max(1, Mathf.CeilToInt(maximum / 2f));
        EnsureHungerCount(iconCount);
        float clamped = Mathf.Clamp(current, 0f, maximum);
        for (int index = 0; index < hunger.Length; index++)
        {
            float points = clamped - index * 2f;
            bool filled = points >= 2f;
            hunger[index].sprite = filled ? fullHungerSprite : emptyHungerSprite;
            hunger[index].color = Color.white;
        }
        ResizeRow(hungerRoot, iconCount);
    }

    private void EnsureHeartCount(int count)
    {
        if (hearts.Length == count) return;
        foreach (Image heart in hearts) if (heart != null) Object.Destroy(heart.gameObject);
        hearts = new Image[count];
        halfHeartOverlays = new Image[count];
        for (int index = 0; index < count; index++)
        {
            var heartObject = ClientGameUiElementFactory.Create(healthRoot, $"Heart {index + 1}", typeof(CanvasRenderer), typeof(Image));
            heartObject.layer = canvasObject.layer;
            var rect = heartObject.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(index * HeartStep, 0f);
            rect.sizeDelta = new Vector2(HeartSize, HeartSize);
            Image image = heartObject.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = true;
            image.sprite = emptySprite;
            hearts[index] = image;

            var overlayObject = ClientGameUiElementFactory.Create(rect, "Half fill", typeof(CanvasRenderer), typeof(Image));
            overlayObject.layer = canvasObject.layer;
            RectTransform overlayRect = overlayObject.GetComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;
            Image overlay = overlayObject.GetComponent<Image>();
            overlay.raycastTarget = false;
            overlay.preserveAspect = true;
            overlay.sprite = halfSprite;
            overlay.enabled = false;
            halfHeartOverlays[index] = overlay;
        }
    }

    private void EnsureArmorCount(int count)
    {
        if (armor.Length == count) return;
        foreach (Image icon in armor) if (icon != null) Object.Destroy(icon.gameObject);
        armor = new Image[count];
        for (int index = 0; index < count; index++)
        {
            var armorObject = ClientGameUiElementFactory.Create(armorRoot, $"Armor {index + 1}", typeof(CanvasRenderer), typeof(Image));
            armorObject.layer = canvasObject.layer;
            var rect = armorObject.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(index * HeartStep, 0f);
            rect.sizeDelta = new Vector2(HeartSize, HeartSize);
            Image image = armorObject.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = true;
            image.sprite = emptyArmorSprite;
            armor[index] = image;
        }
    }

    private void EnsureHungerCount(int count)
    {
        if (hunger.Length == count) return;
        foreach (Image icon in hunger) if (icon != null) Object.Destroy(icon.gameObject);
        hunger = new Image[count];
        for (int index = 0; index < count; index++)
        {
            var iconObject = ClientGameUiElementFactory.Create(hungerRoot, $"Hunger {index + 1}", typeof(CanvasRenderer), typeof(Image));
            iconObject.layer = canvasObject.layer;
            var rect = iconObject.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(index * HeartStep, 0f);
            rect.sizeDelta = new Vector2(HeartSize, HeartSize);
            Image image = iconObject.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = true;
            image.sprite = emptyHungerSprite;
            image.color = Color.white;
            hunger[index] = image;
        }
    }

    public void Dispose()
    {
        statusLayer?.Dispose();
        statusLayer = null;
        canvasObject = null;
        healthRoot = null;
        armorRoot = null;
        hungerRoot = null;
        hearts = System.Array.Empty<Image>();
        halfHeartOverlays = System.Array.Empty<Image>();
        armor = System.Array.Empty<Image>();
        hunger = System.Array.Empty<Image>();
        initialized = false;
    }

    private static RectTransform CreateRow(Transform parent, string name, Vector2 position)
    {
        var rowObject = new GameObject(name, typeof(RectTransform));
        rowObject.layer = UiLayer();
        var rect = (RectTransform)rowObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(10f * HeartStep, HeartSize);
        return rect;
    }

    private static void ResizeRow(RectTransform row, int iconCount)
    {
        if (row != null) row.sizeDelta = new Vector2(iconCount * HeartStep, HeartSize);
    }

    private static int UiLayer()
    {
        int layer = LayerMask.NameToLayer("UI");
        return layer >= 0 ? layer : 5;
    }
}
