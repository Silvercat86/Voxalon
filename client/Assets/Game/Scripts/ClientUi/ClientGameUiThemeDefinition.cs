using UnityEngine;

public enum ClientGameUiColorRole { Custom, Background, Surface, Text, MutedText, Accent, Danger }
public enum ClientGameUiFontRole { Custom, Body, Heading }

/// <summary>Semantic presentation tokens shared by any Unity UI renderer backend.</summary>
[CreateAssetMenu(menuName = "Game/Client UI Theme")]
public sealed class ClientGameUiThemeDefinition : ScriptableObject
{
    [SerializeField] private Color background = new Color(.035f, .045f, .065f, .96f);
    [SerializeField] private Color surface = new Color(.09f, .11f, .15f, .94f);
    [SerializeField] private Color text = new Color(.94f, .96f, 1f, 1f);
    [SerializeField] private Color mutedText = new Color(.68f, .72f, .8f, 1f);
    [SerializeField] private Color accent = new Color(.25f, .72f, 1f, 1f);
    [SerializeField] private Color danger = new Color(.9f, .25f, .22f, 1f);
    [SerializeField, Min(1f)] private float bodyFontSize = 24f;
    [SerializeField, Min(1f)] private float headingFontSize = 36f;

    public float BodyFontSize => bodyFontSize;
    public float HeadingFontSize => headingFontSize;
    public float Resolve(ClientGameUiFontRole role, float fallback)
        => role == ClientGameUiFontRole.Body ? bodyFontSize :
            role == ClientGameUiFontRole.Heading ? headingFontSize : fallback;

    public Color Resolve(ClientGameUiColorRole role, Color fallback)
    {
        return role switch
        {
            ClientGameUiColorRole.Background => background,
            ClientGameUiColorRole.Surface => surface,
            ClientGameUiColorRole.Text => text,
            ClientGameUiColorRole.MutedText => mutedText,
            ClientGameUiColorRole.Accent => accent,
            ClientGameUiColorRole.Danger => danger,
            _ => fallback
        };
    }
}
