using UnityEngine;

/// <summary>Serialized composition root for one game package.</summary>
[CreateAssetMenu(menuName = "Game/Runtime Package")]
public sealed class GameRuntimePackageDefinition : ScriptableObject
{
    [SerializeField] private ClientGameDefinition clientRuntime;
    [SerializeField] private GameObject runtimePrefab;
    [SerializeField] private GameProductDefinition defaultMode;
    [SerializeField] private GameContentCatalog contentCatalog;

    public ClientGameDefinition ClientRuntime => clientRuntime;
    public GameObject RuntimePrefab => clientRuntime != null ? clientRuntime.RuntimePrefab : runtimePrefab;
    public GameProductDefinition DefaultProduct => defaultMode;
    public GameModeDefinition DefaultMode => defaultMode as GameModeDefinition;
    public GameContentCatalog ContentCatalog => contentCatalog;
}
