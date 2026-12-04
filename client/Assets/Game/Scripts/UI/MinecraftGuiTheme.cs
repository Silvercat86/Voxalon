using UnityEngine;
using UnityEngine.UI;

public static class MinecraftGuiTheme
{
    public const string ThemeId = "CustomGui";
    public static readonly Color WindowBackdropColor = new Color(.02f, .03f, .05f, .8f);
    public const float WindowPixelsPerUnitMultiplier = 0.2f;
    public const float SlotPixelsPerUnitMultiplier = 0.2f;
    public const string WindowResourcePath = "Content/Gui/CustomGui/Primitives/panel";
    public const string SlotResourcePath = "Content/Gui/CustomGui/Primitives/slot";
    public const string SelectionResourcePath = "Content/Gui/CustomGui/Primitives/selection";
    public const string ToolbeltResourcePath = "Content/Gui/CustomGui/Primitives/toolbelt";
    public const string ButtonResourcePath = "Content/Gui/CustomGui/Primitives/button";
    public const string ButtonPressedResourcePath = "Content/Gui/CustomGui/Primitives/button_pressed";
    public const string InventoryResourcePath = "Content/Gui/CustomGui/inventory";
    public const string EmptyHeartResourcePath = "Content/Gui/CustomGui/Hud/Primitives/heart_empty";
    public const string FullHeartResourcePath = "Content/Gui/CustomGui/Hud/Primitives/heart_full";
    public const string HalfHeartResourcePath = "Content/Gui/CustomGui/Hud/Primitives/heart_half";
    public const string EmptyArmorResourcePath = "Content/Gui/CustomGui/Hud/Primitives/armor_empty";
    public const string FullArmorResourcePath = "Content/Gui/CustomGui/Hud/Primitives/armor_full";
    public const string HalfArmorResourcePath = "Content/Gui/CustomGui/Hud/Primitives/armor_half";
    public const string EmptyHungerResourcePath = "Content/Gui/CustomGui/Hud/Primitives/hunger_empty";
    public const string FullHungerResourcePath = "Content/Gui/CustomGui/Hud/Primitives/hunger_full";
    public const string GoldCoinResourcePath = "Content/Gui/CustomGui/Hud/Primitives/gold_coin";
    public const string FurnaceFireResourcePath = "Content/Gui/CustomGui/Primitives/furnace_fire";
    public const string FurnaceArrowResourcePath = "Content/Gui/CustomGui/Primitives/furnace_arrow";
    private static readonly string[] EquipmentPlaceholderPaths =
    {
        "Content/Gui/CustomGui/Primitives/empty_armor_slot_helmet",
        "Content/Gui/CustomGui/Primitives/empty_armor_slot_chestplate",
        "Content/Gui/CustomGui/Primitives/empty_armor_slot_leggings",
        "Content/Gui/CustomGui/Primitives/empty_armor_slot_boots"
    };
    private static readonly Sprite[] equipmentPlaceholderSprites = new Sprite[4];

    private static Sprite windowSprite;
    private static Sprite slotSprite;
    private static Sprite selectionSprite;
    private static Sprite toolbeltSprite;
    private static Sprite buttonSprite;
    private static Sprite buttonPressedSprite;
    private static Sprite inventorySprite;
    private static Sprite emptyHeartSprite;
    private static Sprite fullHeartSprite;
    private static Sprite halfHeartSprite;
    private static Sprite emptyArmorSprite;
    private static Sprite fullArmorSprite;
    private static Sprite halfArmorSprite;
    private static Sprite emptyHungerSprite;
    private static Sprite fullHungerSprite;
    private static Sprite goldCoinSprite;
    private static Sprite furnaceFireSprite;
    private static Sprite furnaceArrowSprite;
    private static Sprite meteorArrowSprite;
    private static Sprite logoSprite;
    private static Sprite mainMenuBackgroundSprite;

    /// <summary>Resolves only image names advertised by the server UI contract.</summary>
    public static Sprite GetServerUiSprite(string asset)
    {
        switch (asset)
        {
            case "window": return windowSprite ??= LoadImportedSprite(WindowResourcePath);
            case "slot": return slotSprite ??= LoadImportedSprite(SlotResourcePath);
            case "button": return buttonSprite ??= LoadImportedSprite(ButtonResourcePath);
            case "button_pressed": return buttonPressedSprite ??= LoadImportedSprite(ButtonPressedResourcePath);
            case "selection": return selectionSprite ??= LoadImportedSprite(SelectionResourcePath);
            case "toolbelt": return toolbeltSprite ??= LoadImportedSprite(ToolbeltResourcePath);
            case "inventory_panel": return GetInventoryPanelSprite();
            case "gold_coin": return GetGoldCoinSprite();
            case "meteor_arrow": return meteorArrowSprite ??=
                LoadImportedSprite("Content/Gui/CustomGui/Hud/Primitives/meteor_arrow");
            case "furnace_fire": TryGetFurnaceSprites(out Sprite fire, out _); return fire;
            case "furnace_arrow": TryGetFurnaceSprites(out _, out Sprite arrow); return arrow;
            case "heart": case "heart_full": TryGetHeartSprites(out _, out Sprite heart, out _); return heart;
            case "heart_empty": TryGetHeartSprites(out Sprite emptyHeart, out _, out _); return emptyHeart;
            case "heart_half": TryGetHeartSprites(out _, out _, out Sprite halfHeart); return halfHeart;
            case "armor": case "armor_full": TryGetArmorSprites(out _, out Sprite armor, out _); return armor;
            case "armor_empty": TryGetArmorSprites(out Sprite emptyArmor, out _, out _); return emptyArmor;
            case "armor_half": TryGetArmorSprites(out _, out _, out Sprite halfArmor); return halfArmor;
            case "hunger": case "hunger_full": TryGetHungerSprites(out _, out Sprite hunger); return hunger;
            case "hunger_empty": TryGetHungerSprites(out Sprite emptyHunger, out _); return emptyHunger;
            case "empty_armor_slot_helmet": return GetEquipmentPlaceholderSprite(0);
            case "empty_armor_slot_chestplate": return GetEquipmentPlaceholderSprite(1);
            case "empty_armor_slot_leggings": return GetEquipmentPlaceholderSprite(2);
            case "empty_armor_slot_boots": return GetEquipmentPlaceholderSprite(3);
            case "voxalon_logo": return logoSprite ??= SpriteFromTexture(LoadTexture(
                "Content/Gui/CustomGui/voxalon_logo"), "Voxalon Logo");
            case "main_menu_background": return mainMenuBackgroundSprite ??= SpriteFromTexture(
                MainMenuOreBackgroundBuilder.Build(), "Main Menu Background");
            case "mobile_attack": return MobileGameplayControls.GetSwordIcon();
            case "mobile_place": return MobileGameplayControls.GetPointingHandIcon();
            case "mobile_jump": return MobileGameplayControls.GetJumpIcon();
            case "mobile_joystick": return MobileGameplayControls.GetJoystickCircleSprite();
            default: return null;
        }
    }

    public static void ApplyServerUiImage(Image image, string asset)
    {
        if (image == null) return;
        switch (asset)
        {
            case "window": ApplyWindow(image); break;
            case "slot": ApplySlot(image); break;
            case "button": ApplyButtonSurface(image); break;
            case "button_pressed": ApplyPressedButtonSurface(image); break;
            case "selection": ApplySelection(image); break;
            case "toolbelt": ApplyToolbelt(image); break;
            case "inventory_panel": ApplyInventoryWindow(image); break;
            default:
                image.sprite = GetServerUiSprite(asset);
                image.type = Image.Type.Simple;
                image.preserveAspect = true;
                break;
        }
    }

    private static Sprite SpriteFromTexture(Texture2D texture, string name)
    {
        if (texture == null) return null;
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = name;
        return sprite;
    }

    public static bool TryGetFurnaceSprites(out Sprite fire, out Sprite arrow)
    {
        furnaceFireSprite ??= LoadImportedSprite(FurnaceFireResourcePath);
        furnaceArrowSprite ??= LoadImportedSprite(FurnaceArrowResourcePath);
        fire = furnaceFireSprite;
        arrow = furnaceArrowSprite;
        return fire != null && arrow != null;
    }
    public static bool TryGetHeartSprites(out Sprite empty, out Sprite full, out Sprite half)
    {
        emptyHeartSprite ??= LoadImportedSprite(EmptyHeartResourcePath);
        fullHeartSprite ??= LoadImportedSprite(FullHeartResourcePath);
        halfHeartSprite ??= LoadImportedSprite(HalfHeartResourcePath);
        empty = emptyHeartSprite;
        full = fullHeartSprite;
        half = halfHeartSprite;
        return empty != null && full != null && half != null;
    }

    public static bool TryGetArmorSprites(out Sprite empty, out Sprite full, out Sprite half)
    {
        emptyArmorSprite ??= LoadImportedSprite(EmptyArmorResourcePath);
        fullArmorSprite ??= LoadImportedSprite(FullArmorResourcePath);
        halfArmorSprite ??= LoadImportedSprite(HalfArmorResourcePath);
        empty = emptyArmorSprite;
        full = fullArmorSprite;
        half = halfArmorSprite;
        return empty != null && full != null && half != null;
    }

    public static bool TryGetHungerSprites(out Sprite empty, out Sprite full)
    {
        emptyHungerSprite ??= LoadImportedSprite(EmptyHungerResourcePath);
        fullHungerSprite ??= LoadImportedSprite(FullHungerResourcePath);
        empty = emptyHungerSprite;
        full = fullHungerSprite;
        return empty != null && full != null;
    }

    public static Sprite GetGoldCoinSprite() =>
        goldCoinSprite ??= LoadImportedSprite(GoldCoinResourcePath);

    public static Sprite GetEquipmentPlaceholderSprite(int slot)
    {
        if (slot < 0 || slot >= EquipmentPlaceholderPaths.Length) return null;
        return equipmentPlaceholderSprites[slot] ??=
            LoadImportedSprite(EquipmentPlaceholderPaths[slot]);
    }

    public static void ApplyWindow(Image image)
    {
        if (image == null) return;
        windowSprite ??= LoadImportedSprite(WindowResourcePath);
        if (windowSprite == null) return;
        image.sprite = windowSprite;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
        image.pixelsPerUnitMultiplier = WindowPixelsPerUnitMultiplier;
    }

    public static void ApplySlot(Image image)
    {
        if (image == null) return;
        slotSprite ??= LoadImportedSprite(SlotResourcePath);
        if (slotSprite == null) return;
        image.sprite = slotSprite;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
        image.pixelsPerUnitMultiplier = SlotPixelsPerUnitMultiplier;
    }

    public static void ApplySelection(Image image)
    {
        if (image == null) return;
        selectionSprite ??= LoadImportedSprite(SelectionResourcePath);
        if (selectionSprite == null) return;
        image.sprite = selectionSprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = Color.white;
        image.raycastTarget = false;
    }

    public static void ApplyToolbelt(Image image)
    {
        if (image == null) return;
        toolbeltSprite ??= LoadImportedSprite(ToolbeltResourcePath);
        if (toolbeltSprite == null) return;
        image.sprite = toolbeltSprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = false;
        image.color = Color.white;
        image.raycastTarget = false;
    }

    public static void ApplyButton(Button button)
    {
        if (button == null) return;
        Image image = button.targetGraphic as Image ?? button.GetComponent<Image>();
        if (image == null) return;
        ApplyButtonSurface(image);
        buttonPressedSprite ??= LoadImportedSprite(ButtonPressedResourcePath);
        if (buttonSprite == null) return;
        button.targetGraphic = image;
        button.transition = Selectable.Transition.SpriteSwap;
        SpriteState state = button.spriteState;
        state.highlightedSprite = buttonSprite;
        state.selectedSprite = buttonSprite;
        state.pressedSprite = buttonPressedSprite != null ? buttonPressedSprite : buttonSprite;
        button.spriteState = state;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
    }

    public static void ApplyDisabledButtonSurface(Button button)
    {
        if (button == null) return;
        buttonPressedSprite ??= LoadImportedSprite(ButtonPressedResourcePath);
        SpriteState state = button.spriteState;
        state.disabledSprite = buttonPressedSprite;
        button.spriteState = state;
    }

    public static void ApplyButtonSurface(Image image)
    {
        if (image == null) return;
        buttonSprite ??= LoadImportedSprite(ButtonResourcePath);
        if (buttonSprite == null) return;
        image.sprite = buttonSprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = WindowPixelsPerUnitMultiplier;
        image.color = Color.white;
    }

    public static void ApplyPressedButtonSurface(Image image)
    {
        if (image == null) return;
        buttonPressedSprite ??= LoadImportedSprite(ButtonPressedResourcePath);
        if (buttonPressedSprite == null) return;
        image.sprite = buttonPressedSprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = WindowPixelsPerUnitMultiplier;
        image.color = Color.white;
    }

    public static void ApplyInventoryWindow(Image image)
    {
        if (image == null) return;
        image.sprite = GetInventoryPanelSprite();
        if (image.sprite == null) return;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = Color.white;
    }

    private static Sprite GetInventoryPanelSprite()
    {
        if (inventorySprite != null) return inventorySprite;
        Texture2D texture = LoadTexture(InventoryResourcePath);
        if (texture == null) return null;
        inventorySprite = Sprite.Create(texture, new Rect(0f, texture.height - 166f, 176f, 166f),
            new Vector2(.5f, .5f), 1f, 0, SpriteMeshType.FullRect);
        inventorySprite.name = BuildRuntimeSpriteName(InventoryResourcePath);
        return inventorySprite;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        windowSprite = null;
        slotSprite = null;
        selectionSprite = null;
        toolbeltSprite = null;
        buttonSprite = null;
        buttonPressedSprite = null;
        inventorySprite = null;
        emptyHeartSprite = null;
        fullHeartSprite = null;
        halfHeartSprite = null;
        emptyArmorSprite = null;
        fullArmorSprite = null;
        halfArmorSprite = null;
        emptyHungerSprite = null;
        fullHungerSprite = null;
        goldCoinSprite = null;
        furnaceFireSprite = null;
        furnaceArrowSprite = null;
        meteorArrowSprite = null;
        logoSprite = null;
        mainMenuBackgroundSprite = null;
        for (int slot = 0; slot < equipmentPlaceholderSprites.Length; slot++)
            equipmentPlaceholderSprites[slot] = null;
    }

    private static Sprite LoadImportedSprite(string resourcePath)
    {
        Sprite sprite = GameContent.Load<Sprite>(resourcePath);
        if (sprite == null)
            Debug.LogWarning($"Missing imported Minecraft GUI sprite: {resourcePath}");
        return sprite;
    }

    private static string BuildRuntimeSpriteName(string resourcePath) =>
        $"MinecraftGuiTheme/{ThemeId} [{resourcePath}]";

    private static Texture2D LoadTexture(string resourcePath)
    {
        Texture2D texture = GameContent.Load<Texture2D>(resourcePath);
        if (texture == null)
        {
            Debug.LogWarning($"Missing Minecraft GUI theme texture: {resourcePath}");
            return null;
        }
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        return texture;
    }
}
