#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using UnityEngine;
using UnityEngine.Scripting;

[CreateAssetMenu(fileName = "VoxalonOnline", menuName = "Voxalon/Games/Voxalon Online")]
[Preserve]
public sealed class VoxalonOnlineGameDefinition : GameModeDefinition
{
    public override string DisplayName => "VOXALON";
    public override string LocalSaveNamespace => string.Empty;
    public override bool SupportsOnline => true;
    public override GameModeRuntime CreateRuntime() => new VoxalonGameModeRuntime();
}
#endif
