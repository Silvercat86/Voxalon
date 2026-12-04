#if UNITY_EDITOR || CLIENT_GAME_TOPDOWN
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Small top-down game loop that spawns interactable entities through the shared registry.</summary>
public sealed class TopDownCollectionGameModule : ClientGameModuleBehaviour
{
    [SerializeField, Min(1)] private int collectibleCount = 3;
    private readonly HashSet<ClientEntityId> activeCollectibles = new HashSet<ClientEntityId>();
    private IClientEntityRegistry registry;
    private IClientGameUiService ui;
    private IClientGameSaveStore saveStore;
    private IClientGameUiLayer counterLayer;
    private IClientGameUiText counter;
    private GameObject collectibleTemplate;
    private int totalCollectibles;
    private int collectedCount;

    public override void Initialize(ClientGameModuleContext context)
    {
        registry = context.Require<IClientEntityRegistry>();
        ui = context.Require<IClientGameUiService>();
        saveStore = context.Require<IClientGameSaveStore>();
        totalCollectibles = Mathf.Clamp(collectibleCount, 0, 3);
        collectedCount = Mathf.Clamp(saveStore.GetInt("collection.count", 0), 0, totalCollectibles);
    }

    public override void StartModule()
    {
        registry.EntityRegistered += OnEntityRegistered;
        registry.EntityUnregistered += OnEntityUnregistered;
        CreateCounter();
        CreateCollectibles();
        RefreshCounter();
    }

    private void CreateCounter()
    {
        counterLayer = ui.CreateLayerHandle("CollectibleCounter", 20);
        counter = ui.CreateText(counterLayer.Root, "Counter", string.Empty, new ClientGameUiTextOptions
        {
            AnchorMin = new Vector2(0f, 1f),
            AnchorMax = new Vector2(0f, 1f),
            Pivot = new Vector2(0f, 1f),
            AnchoredPosition = new Vector2(32f, -32f),
            Size = new Vector2(720f, 90f),
            FontSize = 34f,
            UseThemeFontSize = true,
            FontRole = ClientGameUiFontRole.Body,
            Color = Color.white,
            UseThemeColor = true,
            ColorRole = ClientGameUiColorRole.Text,
            Alignment = ClientGameUiTextAlignment.Left,
            RaycastTarget = false
        });
    }

    private void CreateCollectibles()
    {
        collectibleTemplate = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        collectibleTemplate.name = "Crystal Entity Template";
        collectibleTemplate.SetActive(false);
        collectibleTemplate.transform.localScale = Vector3.one * .7f;
        collectibleTemplate.AddComponent<ClientEntityIdentity>();
        collectibleTemplate.GetComponent<ClientEntityIdentity>().Kind = "collectible";
        collectibleTemplate.GetComponent<ClientEntityIdentity>().Owner = "TopDownCollection";
        collectibleTemplate.AddComponent<TopDownCollectible>();
        ApplyCrystalColor(collectibleTemplate.GetComponent<Renderer>());

        Vector3[] positions =
        {
            new Vector3(0f, .65f, 4.5f),
            new Vector3(2.5f, .65f, 9f),
            new Vector3(-2.5f, .65f, 13f)
        };
        int count = Mathf.Min(totalCollectibles, positions.Length);
        for (int i = collectedCount; i < count; i++)
        {
            ClientEntityIdentity identity = registry.Spawn(collectibleTemplate, positions[i], Quaternion.identity);
            identity.gameObject.name = "Crystal " + (i + 1);
            identity.gameObject.SetActive(true);
            TopDownCollectible collectible = identity.GetComponent<TopDownCollectible>();
            ClientEntityId id = identity.Id;
            collectible.Initialize(() => Collect(id));
        }

        Destroy(collectibleTemplate);
        collectibleTemplate = null;
    }

    private void Collect(ClientEntityId id)
    {
        if (registry == null || !registry.TryGet(id, out _)) return;
        collectedCount = Mathf.Min(totalCollectibles, collectedCount + 1);
        saveStore?.SetInt("collection.count", collectedCount);
        saveStore?.Save();
        registry.Despawn(id);
    }

    private void OnEntityRegistered(ClientEntityIdentity entity)
    {
        if (entity == null || entity.GetComponent<TopDownCollectible>() == null) return;
        activeCollectibles.Add(entity.Id);
        RefreshCounter();
    }

    private void OnEntityUnregistered(ClientEntityIdentity entity)
    {
        if (entity == null) return;
        activeCollectibles.Remove(entity.Id);
        RefreshCounter();
    }

    private void RefreshCounter()
    {
        if (counter == null) return;
        counter.Text = "Кристаллы: " + collectedCount + "/" + totalCollectibles + "  ·  E — собрать";
    }

    private static void ApplyCrystalColor(Renderer renderer)
    {
        if (renderer == null) return;
        var block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        Color color = new Color(.2f, .85f, 1f, 1f);
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * .5f);
        renderer.SetPropertyBlock(block);
    }

    public override void StopModule()
    {
        if (registry != null)
        {
            registry.EntityRegistered -= OnEntityRegistered;
            registry.EntityUnregistered -= OnEntityUnregistered;
        }
        if (collectibleTemplate != null) Destroy(collectibleTemplate);
        collectibleTemplate = null;
        activeCollectibles.Clear();
        counter?.Dispose();
        counterLayer?.Dispose();
        counter = null;
        counterLayer = null;
        registry = null;
        ui = null;
        saveStore = null;
        counter = null;
    }
}

public sealed class TopDownCollectible : InteractableEntityBehaviour
{
    private Action collect;

    public void Initialize(Action onCollected) => collect = onCollected;

    public override bool CanInteract(EntityInteractionRequest request) => collect != null;

    public override void Interact(EntityInteractionRequest request) => collect?.Invoke();

    private void OnDestroy() => collect = null;
}
#endif
