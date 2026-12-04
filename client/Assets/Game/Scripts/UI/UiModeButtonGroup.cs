using System;
using System.Collections.Generic;
using UnityEngine.UI;

/// <summary>Shared selection state for buttons that switch between views in one window.</summary>
public sealed class UiModeButtonGroup
{
    private readonly Dictionary<string, Button> buttons = new Dictionary<string, Button>(StringComparer.Ordinal);

    public void Register(string mode, Button button)
    {
        if (string.IsNullOrWhiteSpace(mode)) throw new ArgumentException("Mode is required", nameof(mode));
        if (button == null) throw new ArgumentNullException(nameof(button));

        MinecraftGuiTheme.ApplyButton(button);
        SpriteState sprites = button.spriteState;
        sprites.disabledSprite = sprites.pressedSprite;
        button.spriteState = sprites;
        buttons.Add(mode, button);
    }

    public bool Contains(string mode) => mode != null && buttons.ContainsKey(mode);

    public bool AllModesAvailable(Func<string, bool> isAvailable)
    {
        if (isAvailable == null) throw new ArgumentNullException(nameof(isAvailable));
        if (buttons.Count == 0) return false;
        foreach (string mode in buttons.Keys)
            if (!isAvailable(mode)) return false;
        return true;
    }

    public void Select(string mode)
    {
        if (!Contains(mode)) throw new ArgumentException("Unknown mode: " + mode, nameof(mode));
        foreach (KeyValuePair<string, Button> entry in buttons)
            entry.Value.interactable = !string.Equals(entry.Key, mode, StringComparison.Ordinal);
    }
}
