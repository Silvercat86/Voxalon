using UnityEngine;

/// <summary>
/// A standalone game product launched by the shared bootstrap scene. Its runtime package
/// selects a client composition prefab; the scene does not contain that game's world.
/// </summary>
[CreateAssetMenu(fileName = "ClientGame", menuName = "Voxalon/Games/Client Game")]
public sealed class ClientGameProductDefinition : GameProductDefinition
{
    public override string LocalSaveNamespace => "ClientGame_" + Sanitize(ProductId);

    public override string ControlsHint(bool touchControls, bool gestures)
        => RuntimePackage != null && RuntimePackage.ClientRuntime != null
            ? RuntimePackage.ClientRuntime.ControlsHint(touchControls)
            : base.ControlsHint(touchControls, gestures);

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Game";
        char[] chars = value.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-')
                chars[i] = '_';
        return new string(chars);
    }
}
