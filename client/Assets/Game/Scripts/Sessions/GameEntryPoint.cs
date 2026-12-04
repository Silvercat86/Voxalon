using UnityEngine;

/// <summary>
/// The only game-specific object required in a bootstrap scene. The package contains
/// the runtime composition; the scene itself remains a small loading shell.
/// </summary>
[DisallowMultipleComponent]
public sealed class GameEntryPoint : MonoBehaviour
{
    [SerializeField] private GameRuntimePackageDefinition defaultPackage;
    [SerializeField] private GameProductDefinition defaultMode;

    public GameRuntimePackageDefinition DefaultPackage => defaultPackage;
    public GameProductDefinition DefaultProduct => defaultMode != null
        ? defaultMode
        : defaultPackage != null ? defaultPackage.DefaultProduct : null;
    public GameModeDefinition DefaultMode => DefaultProduct as GameModeDefinition;
}
