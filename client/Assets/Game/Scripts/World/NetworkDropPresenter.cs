using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class NetworkDropPresenter : MonoBehaviour
{
    private readonly Dictionary<uint, MiniBlock> drops = new Dictionary<uint, MiniBlock>();
    private World world;
    private IDropEntitySource source;
    private float lastLocalPickupSoundAt = -10f;
    private float lastRemotePickupSoundAt = -10f;

    public void Initialize(World targetWorld, IDropEntitySource dropSource)
    {
        world = targetWorld ?? throw new ArgumentNullException(nameof(targetWorld));
        source = dropSource ?? throw new ArgumentNullException(nameof(dropSource));
        source.DropSpawned += OnSpawned;
        source.DropRemoved += OnRemoved;
        source.DropMotionChanged += OnMotion;
        source.DropPickedUp += OnPickedUp;
    }

    private void OnSpawned(DropEntityEvent value)
    {
        RemoveDrop(value.Id);
        drops[value.Id] = world.GenerateRemoteDrop(value.Id, (Items)value.ItemId, value.Count,
            new Vector3(value.Position.X, value.Position.Y, value.Position.Z));
        if (value.HasMotion && drops[value.Id] != null)
            drops[value.Id].SetRemoteMotion(new Vector3(value.Position.X, value.Position.Y, value.Position.Z),
                new Vector3(value.Velocity.X, value.Velocity.Y, value.Velocity.Z), value.Resting);
    }

    private void OnMotion(DropMotionEvent value)
    {
        if (drops.TryGetValue(value.Id, out MiniBlock drop) && drop != null)
            drop.SetRemoteMotion(new Vector3(value.Position.X, value.Position.Y, value.Position.Z),
                new Vector3(value.Velocity.X, value.Velocity.Y, value.Velocity.Z), value.Resting);
    }

    private void OnRemoved(uint id) => RemoveDrop(id);

    private void RemoveDrop(uint id)
    {
        if (!drops.TryGetValue(id, out MiniBlock drop)) return;
        drops.Remove(id);
        if (drop == null) return;
        Destroy(drop.gameObject);
    }

    private void OnPickedUp(DropPickupEvent pickup)
    {
        if (source is IEntitySource entities && pickup.PickerEntityId == entities.LocalEntityId)
        {
            if (Time.unscaledTime - lastLocalPickupSoundAt < .08f) return;
            lastLocalPickupSoundAt = Time.unscaledTime;
            Player.Instance?.PlayPickupSound();
        }
        else if (world.Player != null &&
            (pickup.Position.ToVector3() - world.Player.position).sqrMagnitude <= 18f * 18f)
        {
            if (Time.unscaledTime - lastRemotePickupSoundAt < .08f) return;
            lastRemotePickupSoundAt = Time.unscaledTime;
            MinecraftSoundEffects.PlayRemotePickup(pickup.Position.ToVector3());
        }
    }

    private void OnDestroy()
    {
        if (source == null) return;
        source.DropSpawned -= OnSpawned;
        source.DropRemoved -= OnRemoved;
        source.DropMotionChanged -= OnMotion;
        source.DropPickedUp -= OnPickedUp;
    }
}
