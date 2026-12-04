using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Runtime picker backed by the shared GameProductCatalog asset.</summary>
public sealed class GameProductSelectionView : MonoBehaviour, IAppScreen
{
    private const float RowStride = 102f;
    private GameObject root;
    private Action<GameProductDefinition> selectProduct;
    private Action returnToMenu;

    public string ScreenId => "product-selection";
    public GameObject Root => root;

    public void Initialize(AppScreenHost host, GameProductCatalog catalog,
        GameProductDefinition selected, Action<GameProductDefinition> onSelect, Action onBack)
    {
        if (root != null) return;
        if (host == null) throw new ArgumentNullException(nameof(host));
        if (catalog == null) throw new ArgumentNullException(nameof(catalog));
        selectProduct = onSelect ?? throw new ArgumentNullException(nameof(onSelect));
        returnToMenu = onBack;

        root = ClientGameUiElementFactory.Create(host.SystemLayer, "GameProductSelection", typeof(CanvasRenderer), typeof(Image));
        Stretch((RectTransform)root.transform);
        root.GetComponent<Image>().color = new Color(.035f, .045f, .065f, .97f);

        TMP_Text title = CreateText(root.transform, "Title", GameLocalization.Text("Выберите игру"), 48f);
        Place(title.rectTransform, new Vector2(0f, 86f), new Vector2(1100f, 76f));
        MinecraftTypography.ApplyAccent(title);

        GameObject viewportObject = ClientGameUiElementFactory.Create(root.transform, "ProductViewport",
            typeof(CanvasRenderer), typeof(Image), typeof(Mask), typeof(ScrollRect));
        RectTransform viewport = (RectTransform)viewportObject.transform;
        Place(viewport, new Vector2(0f, -8f), new Vector2(1160f, 650f));
        viewportObject.GetComponent<Image>().color = new Color(.08f, .095f, .12f, .55f);
        viewportObject.GetComponent<Mask>().showMaskGraphic = true;

        var contentObject = ClientGameUiElementFactory.Create(viewport, "ProductList");
        RectTransform content = (RectTransform)contentObject.transform;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(.5f, 1f);
        content.sizeDelta = new Vector2(0f, Mathf.Max(viewport.rect.height, catalog.Products.Count * RowStride));

        ScrollRect scroll = viewportObject.GetComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 60f;

        for (int i = 0; i < catalog.Products.Count; i++)
        {
            GameProductDefinition product = catalog.Products[i];
            if (product == null) continue;
            bool isSelected = product == selected;
            Button button = MinecraftButtonFactory.Create(content, "Product_" + product.ProductId,
                () => selectProduct(product), isSelected
                    ? product.DisplayName + "  ·  " + GameLocalization.Text("выбрана")
                    : product.DisplayName,
                null, new Vector2(0f, 84f));
            RectTransform buttonRect = (RectTransform)button.transform;
            buttonRect.anchorMin = new Vector2(0f, 1f);
            buttonRect.anchorMax = new Vector2(1f, 1f);
            buttonRect.pivot = new Vector2(.5f, 1f);
            buttonRect.offsetMin = new Vector2(18f, -i * RowStride - 88f);
            buttonRect.offsetMax = new Vector2(-18f, -i * RowStride - 4f);
            button.interactable = !isSelected;
            TMP_Text label = button.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.fontSize = 30f;
                MinecraftTypography.ApplyEmphasis(label);
            }
        }

        Button back = MinecraftButtonFactory.Create(root.transform, "BackToMainMenu",
            () => returnToMenu?.Invoke(), GameLocalization.Text("Назад"), null, new Vector2(360f, 76f));
        Place((RectTransform)back.transform, new Vector2(0f, -398f), new Vector2(360f, 76f));
        host.Register(this);
    }

    private void Update()
    {
        if (root != null && root.activeSelf && Input.GetKeyDown(KeyCode.Escape))
            returnToMenu?.Invoke();
    }

    private void OnDestroy()
    {
        selectProduct = null;
        returnToMenu = null;
    }

    private static TMP_Text CreateText(Transform parent, string name, string value, float size)
    {
        var textObject = ClientGameUiElementFactory.Create(parent, name, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
