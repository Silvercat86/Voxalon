using System;
using System.Collections.Generic;

[Serializable]
public sealed class InventoryItem
{
    public Items Item;
    public int Count;
    public ItemComponents Components;
    // Legacy save field. New gameplay data should use typed Components.
    public Dictionary<string, object> Attributes = new Dictionary<string, object>();
}
