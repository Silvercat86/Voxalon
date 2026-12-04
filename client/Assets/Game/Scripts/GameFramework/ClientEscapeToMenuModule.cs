using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared pause screen for client products; Back toggles it and its actions return to the shell.</summary>
public sealed class ClientEscapeToMenuModule : ClientGameModuleBehaviour, IClientGameTickOrder, IClientGamePausePolicy
{
    private IClientGameApplication application;
    private IClientGameInputService input;
    private IClientGameUiService ui;
    private IClientGameClock clock;
    private IClientGameUiNavigationService navigation;
    private IClientGameUiLayer layer;
    private IDisposable inputBlocker;
    private IDisposable cursorOverride;
    private readonly List<System.IDisposable> elements = new List<System.IDisposable>();
    private bool pauseOpen;

    public int TickOrder => 1000;
    public bool TickWhilePaused => true;

    public override void Initialize(ClientGameModuleContext context)
    {
        application = context.Require<IClientGameApplication>();
        input = context.Require<IClientGameInputService>();
        ui = context.Require<IClientGameUiService>();
        clock = context.Require<IClientGameClock>();
        context.TryGet(out navigation);
    }

    public override void Tick(float deltaSeconds)
    {
        if (input != null && (input.WasPressedThisFrame("System/Back") ||
                              input.WasPressedThisFrame("System/Pause")))
        {
            if (pauseOpen) ClosePause();
            else if (navigation == null || !navigation.NavigateBack()) OpenPause();
        }
    }

    public void RequestExitToMenu() => application?.ExitToMenu();

    private void OpenPause()
    {
        layer = ui.CreateLayerHandle("PauseMenu", 500);
        inputBlocker = ui.AcquireGameplayInputBlocker("Pause menu");
        cursorOverride = ui.AcquireCursorState(CursorLockMode.None, true);
        pauseOpen = true;
        navigation?.NavigateTo("pause");
        clock.SetPaused(true);
        try
        {
            elements.Add(ui.CreatePanel(layer.Root, "Backdrop", new ClientGameUiPanelOptions
            {
                AnchorMin = Vector2.zero,
                AnchorMax = Vector2.one,
                Pivot = new Vector2(.5f, .5f),
                Size = Vector2.zero,
                Color = new Color(.015f, .025f, .045f, .78f),
                UseThemeColor = true,
                ColorRole = ClientGameUiColorRole.Background,
                RaycastTarget = true
            }));

            elements.Add(ui.CreateText(layer.Root, "PauseTitle", "PAUSED", TextOptions(
                new Vector2(.5f, .64f), Vector2.zero, new Vector2(600f, 90f), 42f)));
            IClientGameUiButton resume = ui.CreateButton(layer.Root, "Resume", "Resume", ClosePause,
                ButtonOptions(new Vector2(.5f, .5f), new Vector2(0f, 35f), new Vector2(300f, 64f)));
            elements.Add(resume);
            IClientGameUiButton exit = ui.CreateButton(layer.Root, "ExitToMenu", "Main menu", RequestExitToMenu,
                ButtonOptions(new Vector2(.5f, .5f), new Vector2(0f, -45f), new Vector2(300f, 64f)));
            elements.Add(exit);
            resume.Select();
        }
        catch
        {
            ClosePause();
            throw;
        }
    }

    private void ClosePause()
    {
        if (!pauseOpen) return;
        pauseOpen = false;
        ui?.ClearSelection();
        for (int i = elements.Count - 1; i >= 0; i--) elements[i]?.Dispose();
        elements.Clear();
        inputBlocker?.Dispose();
        inputBlocker = null;
        cursorOverride?.Dispose();
        cursorOverride = null;
        layer?.Dispose();
        layer = null;
        clock?.SetPaused(false);
    }

    private static ClientGameUiTextOptions TextOptions(Vector2 anchor, Vector2 position, Vector2 size, float fontSize)
        => new ClientGameUiTextOptions
        {
            AnchorMin = anchor,
            AnchorMax = anchor,
            Pivot = new Vector2(.5f, .5f),
            AnchoredPosition = position,
            Size = size,
            FontSize = fontSize,
            UseThemeFontSize = true,
            FontRole = ClientGameUiFontRole.Heading,
            Color = Color.white,
            UseThemeColor = true,
            ColorRole = ClientGameUiColorRole.Text,
            Alignment = ClientGameUiTextAlignment.Center,
            RaycastTarget = false
        };

    private static ClientGameUiButtonOptions ButtonOptions(Vector2 anchor, Vector2 position, Vector2 size)
        => new ClientGameUiButtonOptions
        {
            AnchorMin = anchor,
            AnchorMax = anchor,
            Pivot = new Vector2(.5f, .5f),
            AnchoredPosition = position,
            Size = size,
            FontSize = 22f,
            UseThemeFontSize = true,
            FontRole = ClientGameUiFontRole.Body,
            BackgroundColor = new Color(.13f, .22f, .32f, .96f),
            TextColor = Color.white,
            UseThemeColors = true,
            BackgroundRole = ClientGameUiColorRole.Accent,
            TextRole = ClientGameUiColorRole.Text
        };

    public override void StopModule()
    {
        ClosePause();
        clock?.SetPaused(false);
        if (navigation != null && navigation.CurrentScreen == "pause")
        {
            if (!navigation.NavigateBack()) navigation.Reset();
        }
        application = null;
        input = null;
        ui = null;
        clock = null;
        navigation = null;
    }
}
