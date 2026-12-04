using System.Collections.Generic;

public sealed class ChunkRequestLedger
{
    private readonly Dictionary<ChunkPosition, uint> lastGenerations = new Dictionary<ChunkPosition, uint>();
    private readonly Dictionary<ChunkPosition, uint> activeGenerations = new Dictionary<ChunkPosition, uint>();

    public uint Begin(ChunkPosition position)
    {
        uint generation = lastGenerations.TryGetValue(position, out uint current) ? current + 1 : 1;
        if (generation == 0) generation = 1;
        lastGenerations[position] = generation;
        activeGenerations[position] = generation;
        return generation;
    }

    public bool IsCurrent(ChunkPosition position, uint generation) =>
        activeGenerations.TryGetValue(position, out uint current) && current == generation;

    public uint CurrentOrDefault(ChunkPosition position) =>
        activeGenerations.TryGetValue(position, out uint current) ? current : 0;

    public void End(ChunkPosition position) => activeGenerations.Remove(position);
    public void ResetActive() => activeGenerations.Clear();
}
