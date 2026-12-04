using System;
using System.Collections.Generic;
using UnityEngine;

public interface IAppScreen
{
    string ScreenId { get; }
    GameObject Root { get; }
}

/// <summary>Owns full-screen application states above windows, HUD and the world.</summary>
public sealed class AppScreenHost : MonoBehaviour
{
    private readonly Dictionary<string, IAppScreen> screens = new Dictionary<string, IAppScreen>(StringComparer.Ordinal);
    private RectTransform systemLayer;
    private IClientGameUiLayer layerHandle;

    public RectTransform SystemLayer => systemLayer;
    public string ActiveScreenId { get; private set; } = string.Empty;

    public void Initialize(Transform owner)
    {
        if (systemLayer != null) return;
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        ClientGameUiService ui = GetComponent<ClientGameUiService>();
        if (ui == null) ui = gameObject.AddComponent<ClientGameUiService>();
        ui.Initialize(owner);
        layerHandle = ui.CreateLayerHandle("SystemScreenLayer", 500);
        systemLayer = ((IUguiClientGameUiContainer)layerHandle.Root).RectTransform;
    }

    public void Register(IAppScreen screen)
    {
        if (screen == null || string.IsNullOrWhiteSpace(screen.ScreenId) || screen.Root == null)
            throw new ArgumentException("A valid application screen is required", nameof(screen));
        if (screens.ContainsKey(screen.ScreenId)) throw new InvalidOperationException("Duplicate screen: " + screen.ScreenId);
        screens.Add(screen.ScreenId, screen);
        screen.Root.SetActive(false);
    }

    public void ShowExclusive(string screenId)
    {
        if (!screens.TryGetValue(screenId ?? string.Empty, out IAppScreen selected)) return;
        foreach (IAppScreen screen in screens.Values) screen.Root.SetActive(ReferenceEquals(screen, selected));
        ActiveScreenId = screenId;
    }

    public void Hide(string screenId)
    {
        if (!screens.TryGetValue(screenId ?? string.Empty, out IAppScreen screen)) return;
        screen.Root.SetActive(false);
        if (ActiveScreenId == screenId) ActiveScreenId = string.Empty;
    }

    private void OnDestroy()
    {
        layerHandle?.Dispose();
        layerHandle = null;
        systemLayer = null;
        screens.Clear();
    }
}
