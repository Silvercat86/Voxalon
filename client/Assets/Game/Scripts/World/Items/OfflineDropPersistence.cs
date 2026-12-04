using System;
using System.Collections.Generic;
using UnityEngine;

public static class OfflineDropPersistence
{
    private const string SaveKey = "OfflineDropsV1";

    [Serializable] private sealed class SaveData { public DropRecord[] drops; }
    [Serializable] private sealed class DropRecord
    {
        public string id; public int itemId; public int count;
        public float x; public float y; public float z;
        public string expiresAt;
    }

    public static void Track(MiniBlock drop)
    {
        if (drop == null || drop.IsServerAuthoritative || string.IsNullOrWhiteSpace(drop.id)) return;
        List<DropRecord> records = Load();
        records.RemoveAll(value => value.id == drop.id);
        records.Add(new DropRecord
        {
            id = drop.id, itemId = (int)drop.Block, count = drop.BlockCount,
            x = drop.transform.position.x, y = drop.transform.position.y, z = drop.transform.position.z,
            expiresAt = drop.ExpiresAtUnixMilliseconds.ToString()
        });
        Save(records);
    }

    public static void Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        List<DropRecord> records = Load();
        if (records.RemoveAll(value => value.id == id) > 0) Save(records);
    }

    public static void Restore(World world)
    {
        if (world == null || world.IsOnlineWorld) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        List<DropRecord> records = Load();
        bool changed = records.RemoveAll(value => !long.TryParse(value.expiresAt, out long expiresAt) ||
            expiresAt <= now || value.itemId <= 0 || value.count <= 0) > 0;
        foreach (DropRecord record in records)
        {
            long.TryParse(record.expiresAt, out long expiresAt);
            world.GeneratePersistedDrop((Items)record.itemId, record.count,
                new Vector3(record.x, record.y, record.z), record.id, expiresAt);
        }
        if (changed) Save(records);
    }

    private static List<DropRecord> Load()
    {
        if (!ClientCloudPlayerPrefs.HasKey(LocalGameSaveKeys.For(SaveKey))) return new List<DropRecord>();
        try
        {
            SaveData data = JsonUtility.FromJson<SaveData>(ClientCloudPlayerPrefs.GetString(LocalGameSaveKeys.For(SaveKey)));
            if (data?.drops != null)
                foreach (DropRecord drop in data.drops)
                {
                    if (drop == null) continue;
                    if (drop.itemId == 1806) drop.itemId = (int)Items.Dynamite;
                    else if (drop.itemId == 1900) drop.itemId = (int)Items.NetheriteScrap;
                }
            return new List<DropRecord>(data?.drops ?? Array.Empty<DropRecord>());
        }
        catch (Exception exception)
        {
            Debug.LogWarning("Offline drop save was ignored: " + exception.Message);
            return new List<DropRecord>();
        }
    }

    private static void Save(List<DropRecord> records)
    {
        ClientCloudPlayerPrefs.SetString(LocalGameSaveKeys.For(SaveKey), JsonUtility.ToJson(new SaveData { drops = records.ToArray() }));
        ClientCloudPlayerPrefs.Save();
    }
}
