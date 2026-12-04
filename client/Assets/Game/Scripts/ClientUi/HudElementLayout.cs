using UnityEngine;

public sealed class HudElementLayout : MonoBehaviour
{
    public int Order { get; private set; }
    public int Priority { get; private set; }
    public string StableId { get; private set; }

    public void Configure(string stableId, int order, int priority)
    {
        StableId = stableId ?? string.Empty;
        Order = order;
        Priority = priority;
    }
}
