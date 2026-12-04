using UnityEngine;

/// <summary>Optional scene configuration on the World object, read before bootstrap initialization.</summary>
[DisallowMultipleComponent]
public sealed class GameModeSelection : MonoBehaviour
{
    [SerializeField] private GameModeDefinition definition;
    public GameModeDefinition Definition => definition;
}
