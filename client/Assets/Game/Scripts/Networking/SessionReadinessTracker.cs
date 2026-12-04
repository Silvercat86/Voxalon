public sealed class SessionReadinessTracker
{
    private uint localEntityId;
    private bool welcome;
    private bool inventory;
    private bool equipment;
    private bool pose;
    private bool life;

    public bool IsReady => welcome && inventory && equipment && pose && life;

    public void Begin(uint entityId)
    {
        Reset();
        localEntityId = entityId;
        welcome = entityId != 0;
    }

    public void Reset()
    {
        localEntityId = 0;
        welcome = inventory = equipment = pose = life = false;
    }

    public void RecordInventory() => inventory = true;
    public void RecordEquipment(uint entityId) { if (entityId == localEntityId) equipment = true; }
    public void RecordPose(uint entityId) { if (entityId == localEntityId) pose = true; }
    public void RecordLife(uint entityId) { if (entityId == localEntityId) life = true; }
}
