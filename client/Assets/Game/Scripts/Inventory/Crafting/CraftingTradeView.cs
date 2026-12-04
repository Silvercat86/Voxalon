#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Runtime recipe browser styled as a villager trade list, with no scene bindings.</summary>
public sealed class CraftingTradeView : MonoBehaviour
{
    private sealed class RecipeGroupView
    {
        public readonly List<Crafting.RecipeView> Recipes = new List<Crafting.RecipeView>();
        public readonly List<Crafting.RecipeView> SelectionOrder = new List<Crafting.RecipeView>();
        public RawImage Icon;
        public RawImage IngredientBadge;
        public bool SameResultVariants;
        public int PreviewIndex;
    }

    private Crafting crafting;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();
    private RectTransform root;
    private RectTransform listContent;
    private RectTransform ingredientRowsRoot;
    private TMP_Text title;
    private TMP_Text inventoryCountText;
    private RawImage resultIcon;
    private RawImage selectedIngredientBadge;
    private RectTransform nextResultCell;
    private RawImage nextResultIcon;
    private RawImage nextIngredientBadge;
    private Button previousVariantButton;
    private Button nextVariantButton;
    private Button craftButton;
    private readonly List<RawImage> ingredientIcons = new List<RawImage>();
    private readonly List<TMP_Text> ingredientRows = new List<TMP_Text>();
    private readonly List<TMP_Text> ingredientCountRows = new List<TMP_Text>();
    private readonly List<RecipeGroupView> recipeGroups = new List<RecipeGroupView>();
    private readonly Dictionary<string, RecipeGroupView> groupByRecipeId = new Dictionary<string, RecipeGroupView>(StringComparer.Ordinal);
    private float recipeCellSize;
    private float recipeGridStride;
    private float recipeGridMinimumHeight;
    private float nextPreviewAt;

    public bool IsOpen => root != null && root.gameObject.activeSelf;
    public RectTransform WindowRect => root;

    public void Initialize(Transform parent, Crafting controller)
    {
        if (root != null) return;
        crafting = controller ?? throw new ArgumentNullException(nameof(controller));
        UiWindowDefinition definition = UiWindowCatalog.Get("crafting");
        root = CreatePanel(parent, "CraftingTradeScreen", definition.Size);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
        root.anchoredPosition = Vector2.zero;

        title = CreateText(root, "Title", 34f, TextAlignmentOptions.TopLeft);
        LocalizedLabel.Bind(title, "Крафт");
        MinecraftTypography.ApplyStrong(title);
        Place(title.rectTransform, new Vector2(42f, -35f), new Vector2(500f, 52f));

        const float outerMargin = 42f;
        const float sideMargin = outerMargin;
        const float contentTop = 112f;
        const float bottomMargin = outerMargin;
        const float columnGap = 38f;
        float contentHeight = definition.Size.y - contentTop - bottomMargin;
        float availableWidth = definition.Size.x - sideMargin * 2f - columnGap;
        float gridWidth = Mathf.Floor(availableWidth * .47f);
        float detailWidth = availableWidth - gridWidth;
        BuildRecipeList(root, new Vector2(sideMargin, -contentTop), new Vector2(gridWidth, contentHeight));
        BuildSelectedRecipe(root, new Vector2(sideMargin + gridWidth + columnGap, -contentTop),
            new Vector2(detailWidth, contentHeight), bottomMargin);
        bindings.Bind(() => crafting.SelectionChanged += OnSelectionChanged,
            () => crafting.SelectionChanged -= OnSelectionChanged);
        bindings.Bind(() => crafting.AvailabilityChanged += OnAvailabilityChanged,
            () => crafting.AvailabilityChanged -= OnAvailabilityChanged);
        bindings.Bind(() => crafting.RecipesChanged += OnRecipesChanged,
            () => crafting.RecipesChanged -= OnRecipesChanged);
        bindings.Bind(() => GameLocalization.Changed += OnLanguageChanged,
            () => GameLocalization.Changed -= OnLanguageChanged);
        root.gameObject.SetActive(false);
    }

    public void Open()
    {
        if (root == null) return;
        root.gameObject.SetActive(true);
        nextPreviewAt = Time.unscaledTime + 1.5f;
        RefreshSelectedRecipe(crafting.Selected);
    }

    private void Update()
    {
        if (!IsOpen || Time.unscaledTime < nextPreviewAt) return;
        nextPreviewAt = Time.unscaledTime + 1.5f;
        foreach (RecipeGroupView group in recipeGroups)
        {
            if (group.Recipes.Count < 2) continue;
            group.PreviewIndex = (group.PreviewIndex + 1) % group.Recipes.Count;
            RefreshGroupIcon(group);
        }
    }

    public void Close()
    {
        if (root != null) root.gameObject.SetActive(false);
    }

    private void BuildRecipeList(Transform parent, Vector2 position, Vector2 size)
    {
        const int recipeGridColumns = 4;
        var scrollObject = ClientGameUiElementFactory.Create(parent, "RecipeList", typeof(Image), typeof(ScrollRect));
        RectTransform scroll = (RectTransform)scrollObject.transform;
        Place(scroll, position, size);
        scroll.GetComponent<Image>().color = new Color(0f, 0f, 0f, .22f);

        var viewportObject = ClientGameUiElementFactory.Create(scroll, "Viewport", typeof(Image), typeof(Mask));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        Stretch(viewport);
        Image viewportImage = viewport.GetComponent<Image>();
        viewportImage.color = Color.white;
        viewportImage.raycastTarget = true;
        viewport.GetComponent<Mask>().showMaskGraphic = false;

        var contentObject = ClientGameUiElementFactory.Create(viewport, "Content", typeof(GridLayoutGroup));
        listContent = (RectTransform)contentObject.transform;
        listContent.anchorMin = new Vector2(0f, 1f);
        listContent.anchorMax = new Vector2(1f, 1f);
        listContent.pivot = new Vector2(.5f, 1f);
        listContent.anchoredPosition = Vector2.zero;

        GridLayoutGroup grid = contentObject.GetComponent<GridLayoutGroup>();
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = recipeGridColumns;
        recipeCellSize = Mathf.Floor((size.x - 50f) / recipeGridColumns);
        recipeGridStride = recipeCellSize + 10f;
        recipeGridMinimumHeight = size.y;
        grid.cellSize = new Vector2(recipeCellSize, recipeCellSize);
        grid.spacing = new Vector2(10f, 10f);
        grid.padding = new RectOffset(10, 10, 10, 10);

        ScrollRect scrollRect = scroll.GetComponent<ScrollRect>();
        scrollRect.viewport = viewport;
        scrollRect.content = listContent;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 32f;

        RebuildRecipeGrid();
    }

    private void RebuildRecipeGrid()
    {
        if (listContent == null) return;
        const int columns = 4;
        foreach (Transform child in listContent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        recipeGroups.Clear();
        groupByRecipeId.Clear();
        var groupsByKey = new Dictionary<string, RecipeGroupView>(StringComparer.Ordinal);
        foreach (Crafting.RecipeView recipe in crafting.Recipes)
        {
            string groupKey = string.IsNullOrEmpty(recipe.Group) ? "recipe:" + recipe.Id : "group:" + recipe.Group;
            if (!groupsByKey.TryGetValue(groupKey, out RecipeGroupView group))
            {
                group = new RecipeGroupView();
                groupsByKey.Add(groupKey, group);
                recipeGroups.Add(group);
            }
            group.Recipes.Add(recipe);
            groupByRecipeId.Add(recipe.Id, group);
        }
        foreach (RecipeGroupView group in recipeGroups)
        {
            RefreshSelectionOrder(group);
            group.PreviewIndex = 0;
            group.SameResultVariants = group.Recipes.Count > 1 &&
                group.Recipes.TrueForAll(recipe => recipe.Result.Item == group.Recipes[0].Result.Item);
            group.Icon = CreateRecipeButton(listContent, group.Recipes[group.PreviewIndex], recipeCellSize,
                () => SelectFirstRecipe(group), group.SameResultVariants,
                out RawImage ingredientBadge);
            group.IngredientBadge = ingredientBadge;
            RefreshGroupIcon(group);
        }
        int rows = Mathf.CeilToInt(recipeGroups.Count / (float)columns);
        float contentHeight = Mathf.Max(recipeGridMinimumHeight, rows * recipeGridStride + 20f);
        listContent.sizeDelta = new Vector2(0f, contentHeight);
    }

    private static void RefreshGroupIcon(RecipeGroupView group)
    {
        if (group.Icon != null)
            MinecraftItemGraphic.Apply(group.Icon, group.Recipes[group.PreviewIndex].Result.Item, Color.white);
        if (group.IngredientBadge != null)
            MinecraftItemGraphic.Apply(group.IngredientBadge,
                group.Recipes[group.PreviewIndex].Ingredients[0].Item, Color.white);
    }

    private void RefreshSelectionOrder(RecipeGroupView group)
    {
        group.SelectionOrder.Clear();
        var unavailable = new List<Crafting.RecipeView>();
        foreach (Crafting.RecipeView recipe in group.Recipes)
            if (crafting.CanCraft(recipe))
                group.SelectionOrder.Add(recipe);
            else
                unavailable.Add(recipe);
        group.SelectionOrder.AddRange(unavailable);
    }

    private void SelectFirstRecipe(RecipeGroupView group)
    {
        RefreshSelectionOrder(group);
        if (group.SelectionOrder.Count > 0)
            crafting.Select(group.SelectionOrder[0].Id);
    }

    private void BuildSelectedRecipe(Transform parent, Vector2 position, Vector2 size, float outerInset)
    {
        RectTransform detail = CreatePanel(parent, "RecipeDetails", size);
        Place(detail, position, size);
        detail.GetComponent<Image>().pixelsPerUnitMultiplier = .3f;
        const float detailInset = 35f;
        float innerWidth = size.x - detailInset * 2f;

        float headerTop = -outerInset - detail.anchoredPosition.y;
        const float headerBottom = -117f;
        float headerHeight = headerTop - headerBottom;
        Button header = MinecraftButtonFactory.Create(detail, "SelectedRecipeHeader", null,
            string.Empty, null, new Vector2(size.x, headerHeight));
        RectTransform headerRect = (RectTransform)header.transform;
        Place(headerRect, new Vector2(0f, headerTop), new Vector2(size.x, headerHeight));
        Image headerImage = header.GetComponent<Image>();
        headerImage.raycastTarget = false;
        SpriteState headerSprites = header.spriteState;
        headerSprites.disabledSprite = headerImage.sprite;
        header.spriteState = headerSprites;
        header.interactable = false;

        const float mainSlotSize = 94f;
        const float nextSlotSize = 70f;
        const float headerInset = 24f;
        const float slotGap = 14f;
        const float controlAreaLeft = 236f;
        const float arrowHeight = 60f;
        const float arrowGap = 12f;
        float slotAreaInset = (controlAreaLeft - mainSlotSize - nextSlotSize - slotGap) * .5f;
        float controlAreaWidth = size.x - controlAreaLeft - headerInset;
        float arrowWidth = (controlAreaWidth - arrowGap) * .5f;
        RectTransform selectedCell = CreateItemCell(headerRect, "SelectedResultCell",
            new Vector2(slotAreaInset, -(headerHeight - mainSlotSize) * .5f), mainSlotSize, 1f);
        resultIcon = CreatePlainItemIcon(selectedCell, "Result", new Vector2(12f, -12f), new Vector2(70f, 70f));
        selectedIngredientBadge = CreatePlainItemIcon(selectedCell, "SelectedIngredientBadge",
            new Vector2(64f, -64f), new Vector2(26f, 26f));
        nextResultCell = CreateItemCell(headerRect, "NextResultCell",
            new Vector2(slotAreaInset + mainSlotSize + slotGap, -(headerHeight - nextSlotSize) * .5f),
            nextSlotSize, .55f);
        nextResultIcon = CreatePlainItemIcon(nextResultCell, "NextResult", new Vector2(9f, -9f), new Vector2(52f, 52f));
        nextIngredientBadge = CreatePlainItemIcon(nextResultCell, "NextIngredientBadge",
            new Vector2(46f, -46f), new Vector2(20f, 20f));
        previousVariantButton = MinecraftButtonFactory.Create(headerRect, "PreviousRecipeVariant",
            () => SelectAdjacentVariant(-1), "←", null, new Vector2(arrowWidth, arrowHeight));
        Place((RectTransform)previousVariantButton.transform, new Vector2(controlAreaLeft, -104f),
            new Vector2(arrowWidth, arrowHeight));
        nextVariantButton = MinecraftButtonFactory.Create(headerRect, "NextRecipeVariant",
            () => SelectAdjacentVariant(1), "→", null, new Vector2(arrowWidth, arrowHeight));
        Place((RectTransform)nextVariantButton.transform, new Vector2(controlAreaLeft + arrowWidth + arrowGap, -104f),
            new Vector2(arrowWidth, arrowHeight));
        title = CreateText(headerRect, "SelectedTitle", 30f, TextAlignmentOptions.Center);
        MinecraftTypography.ApplyStrong(title);
        Place(title.rectTransform, new Vector2(controlAreaLeft, -28f), new Vector2(controlAreaWidth, 60f));

        const float craftHeight = 74f;
        float craftTop = -size.y + detailInset + craftHeight;
        float ingredientsTop = headerBottom - detailInset;
        float ingredientsHeight = ingredientsTop - (craftTop + detailInset);
        RectTransform ingredientsZone = CreateButtonSurface(detail, "RequiredItems",
            new Vector2(innerWidth, ingredientsHeight));
        Place(ingredientsZone, new Vector2(detailInset, ingredientsTop),
            new Vector2(innerWidth, ingredientsHeight));
        var ingredientRowsObject = ClientGameUiElementFactory.Create(ingredientsZone, "IngredientRows");
        ingredientRowsRoot = (RectTransform)ingredientRowsObject.transform;
        Place(ingredientRowsRoot, new Vector2(24f, -24f),
            new Vector2(innerWidth - 48f, ingredientsHeight - 48f));
        inventoryCountText = CreateText(ingredientRowsRoot, "InventoryCount", 32f,
            TextAlignmentOptions.MidlineLeft);

        craftButton = MinecraftButtonFactory.Create(detail, "Craft", OnCraftClicked, "Создать", null,
            new Vector2(innerWidth, craftHeight));
        Place((RectTransform)craftButton.transform, new Vector2(detailInset, craftTop),
            new Vector2(innerWidth, craftHeight));
    }

    private void OnSelectionChanged(Crafting.RecipeView recipe)
    {
        if (IsOpen) RefreshSelectedRecipe(recipe);
    }

    private void SelectAdjacentVariant(int direction)
    {
        Crafting.RecipeView recipe = crafting.Selected;
        if (recipe == null || !groupByRecipeId.TryGetValue(recipe.Id, out RecipeGroupView group) ||
            group.SelectionOrder.Count < 2)
            return;
        int index = group.SelectionOrder.IndexOf(recipe);
        int nextIndex = (index + direction + group.SelectionOrder.Count) % group.SelectionOrder.Count;
        crafting.Select(group.SelectionOrder[nextIndex].Id);
    }

    private void OnAvailabilityChanged()
    {
        foreach (RecipeGroupView group in recipeGroups)
            RefreshSelectionOrder(group);
        if (IsOpen) RefreshSelectedRecipe(crafting.Selected);
    }

    private void OnRecipesChanged()
    {
        RebuildRecipeGrid();
    }

    private void OnLanguageChanged()
    {
        RebuildRecipeGrid();
        if (IsOpen) RefreshSelectedRecipe(crafting.Selected);
    }

    private void RefreshSelectedRecipe(Crafting.RecipeView recipe)
    {
        if (recipe == null)
        {
            title.text = GameLocalization.Text("Нет доступных рецептов");
            MinecraftItemGraphic.Clear(resultIcon);
            MinecraftItemGraphic.Clear(selectedIngredientBadge);
            MinecraftItemGraphic.Clear(nextResultIcon);
            MinecraftItemGraphic.Clear(nextIngredientBadge);
            nextResultCell.gameObject.SetActive(false);
            previousVariantButton.gameObject.SetActive(false);
            nextVariantButton.gameObject.SetActive(false);
            foreach (RawImage icon in ingredientIcons) icon.gameObject.SetActive(false);
            foreach (TMP_Text row in ingredientRows) row.gameObject.SetActive(false);
            foreach (TMP_Text row in ingredientCountRows) row.gameObject.SetActive(false);
            inventoryCountText.text = string.Empty;
            craftButton.interactable = false;
            return;
        }
        bool hasVariants = groupByRecipeId.TryGetValue(recipe.Id, out RecipeGroupView selectedGroup) &&
                           selectedGroup.Recipes.Count > 1;
        bool showIngredientBadge = hasVariants && selectedGroup.SameResultVariants;
        title.text = Crafting.GetItemName(recipe.Result.Item);
        if (showIngredientBadge)
            title.text += " · " + Crafting.GetItemName(recipe.Ingredients[0].Item);
        selectedIngredientBadge.gameObject.SetActive(showIngredientBadge);
        if (showIngredientBadge)
            MinecraftItemGraphic.Apply(selectedIngredientBadge, recipe.Ingredients[0].Item, Color.white);
        nextResultCell.gameObject.SetActive(hasVariants);
        previousVariantButton.gameObject.SetActive(hasVariants);
        nextVariantButton.gameObject.SetActive(hasVariants);
        if (hasVariants)
        {
            int index = selectedGroup.SelectionOrder.IndexOf(recipe);
            Crafting.RecipeView next = selectedGroup.SelectionOrder[(index + 1) % selectedGroup.SelectionOrder.Count];
            MinecraftItemGraphic.Apply(nextResultIcon, next.Result.Item, new Color(1f, 1f, 1f, .6f));
            nextIngredientBadge.gameObject.SetActive(showIngredientBadge);
            if (showIngredientBadge)
                MinecraftItemGraphic.Apply(nextIngredientBadge, next.Ingredients[0].Item, Color.white);
        }
        RefreshIngredientRows(recipe);
        inventoryCountText.text = GameLocalization.Text("В инвентаре:") + " " +
                                  crafting.CountInInventory(recipe.Result);
        MinecraftItemGraphic.Apply(resultIcon, recipe.Result.Item, Color.white);
        craftButton.interactable = crafting.CanCraft(recipe);
    }

    private void RefreshIngredientRows(Crafting.RecipeView recipe)
    {
        int areaCount = Mathf.Max(4, recipe.Ingredients.Count) + 1;
        float areaHeight = ingredientRowsRoot.rect.height / areaCount;
        float fontSize = Mathf.Clamp(areaHeight * .7f, 14f, 32f);
        const float countWidth = 130f;
        const float iconGap = 8f;
        while (ingredientRows.Count < recipe.Ingredients.Count)
        {
            int index = ingredientRows.Count;
            ingredientIcons.Add(CreatePlainItemIcon(ingredientRowsRoot, "IngredientIcon_" + index,
                Vector2.zero, Vector2.zero));
            TMP_Text row = CreateText(ingredientRowsRoot, "Ingredient_" + index, fontSize,
                TextAlignmentOptions.MidlineLeft);
            row.textWrappingMode = TextWrappingModes.NoWrap;
            row.overflowMode = TextOverflowModes.Ellipsis;
            ingredientRows.Add(row);
            TMP_Text count = CreateText(ingredientRowsRoot, "IngredientCount_" + index,
                fontSize, TextAlignmentOptions.MidlineRight);
            count.textWrappingMode = TextWrappingModes.NoWrap;
            ingredientCountRows.Add(count);
        }

        for (int index = 0; index < ingredientRows.Count; index++)
        {
            RawImage icon = ingredientIcons[index];
            TMP_Text row = ingredientRows[index];
            TMP_Text count = ingredientCountRows[index];
            if (index >= recipe.Ingredients.Count)
            {
                icon.gameObject.SetActive(false);
                row.gameObject.SetActive(false);
                count.gameObject.SetActive(false);
                continue;
            }

            InventoryItem ingredient = recipe.Ingredients[index];
            icon.gameObject.SetActive(true);
            row.gameObject.SetActive(true);
            count.gameObject.SetActive(true);
            Place(icon.rectTransform, new Vector2(0f, -index * areaHeight),
                new Vector2(areaHeight, areaHeight));
            MinecraftItemGraphic.Apply(icon, ingredient.Item, Color.white);
            float nameLeft = areaHeight + iconGap;
            Place(row.rectTransform, new Vector2(nameLeft, -index * areaHeight),
                new Vector2(ingredientRowsRoot.rect.width - nameLeft - countWidth, areaHeight));
            Place(count.rectTransform, new Vector2(ingredientRowsRoot.rect.width - countWidth,
                -index * areaHeight), new Vector2(countWidth, areaHeight));
            row.fontSize = fontSize;
            count.fontSize = fontSize;
            int available = crafting.CountInInventory(ingredient);
            Color color = available >= ingredient.Count ? Color.white : new Color32(255, 120, 120, 255);
            row.text = Crafting.GetItemName(ingredient.Item);
            count.text = available + "/" + ingredient.Count;
            row.color = color;
            count.color = color;
        }
        inventoryCountText.fontSize = fontSize;
        Place(inventoryCountText.rectTransform, new Vector2(0f, -(areaCount - 1) * areaHeight),
            new Vector2(ingredientRowsRoot.rect.width, areaHeight));
    }

    private void OnCraftClicked()
    {
        crafting.CraftSelected();
        RefreshSelectedRecipe(crafting.Selected);
    }

    private static RectTransform CreatePanel(Transform parent, string name, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        rect.sizeDelta = size;
        MinecraftGuiTheme.ApplyWindow(value.GetComponent<Image>());
        return rect;
    }

    private static RectTransform CreateButtonSurface(Transform parent, string name, Vector2 size)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)value.transform;
        rect.sizeDelta = size;
        Image image = value.GetComponent<Image>();
        MinecraftGuiTheme.ApplyButtonSurface(image);
        image.raycastTarget = false;
        return rect;
    }

    private static RawImage CreatePlainItemIcon(Transform parent, string name, Vector2 position, Vector2 size)
    {
        var icon = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(RawImage));
        RectTransform rect = (RectTransform)icon.transform;
        Place(rect, position, size);
        icon.GetComponent<RawImage>().raycastTarget = false;
        return icon.GetComponent<RawImage>();
    }

    private static RectTransform CreateItemCell(Transform parent, string name, Vector2 position, float size, float opacity)
    {
        var cell = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(Image));
        RectTransform rect = (RectTransform)cell.transform;
        Place(rect, position, new Vector2(size, size));
        Image image = cell.GetComponent<Image>();
        MinecraftGuiTheme.ApplySlot(image);
        image.color = new Color(1f, 1f, 1f, opacity);
        image.raycastTarget = false;
        return rect;
    }

    private static RawImage CreateRecipeButton(Transform parent, Crafting.RecipeView recipe, float cellSize,
        UnityEngine.Events.UnityAction onClick, bool showIngredientBadge, out RawImage ingredientBadge)
    {
        ClientGameUiService ui = parent.GetComponentInParent<ClientGameUiService>();
        if (ui == null) throw new InvalidOperationException("Crafting UI requires a Game.UI layer");
        IClientGameUiButton handle = ui.CreateButton(new UguiClientGameUiContainer((RectTransform)parent),
            "Recipe_" + recipe.Id, string.Empty, () => onClick?.Invoke(), new ClientGameUiButtonOptions
            {
                OmitLabel = true,
                AnchorMin = new Vector2(.5f, .5f),
                AnchorMax = new Vector2(.5f, .5f),
                Pivot = new Vector2(.5f, .5f),
                Size = new Vector2(cellSize, cellSize),
                BackgroundColor = Color.white
            });
        Button button = ((IUguiClientGameUiButton)handle).NativeButton;
        RectTransform rect = (RectTransform)button.transform;
        MinecraftGuiTheme.ApplyButton(button);
        float iconSize = Mathf.Floor(cellSize * .73f);
        float offset = Mathf.Floor((cellSize - iconSize) * .5f);
        RawImage icon = CreatePlainItemIcon(rect, "Icon", new Vector2(offset, -offset), new Vector2(iconSize, iconSize));
        MinecraftItemGraphic.Apply(icon, recipe.Result.Item, Color.white);
        ingredientBadge = null;
        if (showIngredientBadge)
        {
            float badgeSize = Mathf.Floor(cellSize * .32f);
            ingredientBadge = CreatePlainItemIcon(rect, "IngredientBadge",
                new Vector2(cellSize - badgeSize - 4f, -(cellSize - badgeSize - 4f)),
                new Vector2(badgeSize, badgeSize));
        }
        return icon;
    }

    private static TMP_Text CreateText(Transform parent, string name, float size, TextAlignmentOptions alignment)
    {
        var value = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = value.GetComponent<TMP_Text>();
        text.fontSize = size;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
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
#endif
