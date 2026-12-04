using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Composes overlapping UI input locks without bypassing readiness, death or platform gates.</summary>
public sealed class UiInputCoordinator : MonoBehaviour, IClientGameUiInputContext, IClientGameInputGate
{
    private sealed class InputLease : IDisposable
    {
        private UiInputCoordinator coordinator;
        private readonly string key;
        public InputLease(UiInputCoordinator coordinator, string key)
        {
            this.coordinator = coordinator;
            this.key = key;
        }
        public void Dispose()
        {
            if (coordinator == null) return;
            coordinator.Release(key);
            coordinator = null;
        }
    }

    private readonly HashSet<string> blockers = new HashSet<string>(StringComparer.Ordinal);
    private int nextLeaseId;
    private PlayerInputReader input;
    private Func<bool> isDead;

    public bool IsBlocked => blockers.Count > 0;
    public bool GameplayInputEnabled => input != null && input.GameplayInputEnabled;
    public bool IsHeld(string owner) => !string.IsNullOrWhiteSpace(owner) && blockers.Contains(owner);

    public void Initialize(PlayerInputReader source, Func<bool> playerDead)
    {
        if (input != null) return;
        input = source ?? throw new ArgumentNullException(nameof(source));
        isDead = playerDead ?? throw new ArgumentNullException(nameof(playerDead));
        Apply();
    }

    public void Acquire(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner)) throw new ArgumentException("UI lock owner is required", nameof(owner));
        blockers.Add(owner);
        Apply();
    }

    public void Release(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner)) return;
        blockers.Remove(owner);
        Apply();
    }

    public void Refresh() => Apply();

    public IDisposable AcquireModalContext(string owner)
    {
        string key = "modal:" + (owner ?? "ui") + ":" + ++nextLeaseId;
        Acquire(key);
        return new InputLease(this, key);
    }

    public void SetGameplayInputEnabled(bool enabled)
    {
        if (enabled) Release("ui-service");
        else Acquire("ui-service");
    }

    private void Apply()
    {
        if (input == null) return;
        bool allowGameplay = blockers.Count == 0 && !isDead();
        input.SetGameplayEnabled(allowGameplay);
        if (allowGameplay) CursorLockController.RequestGameplayLock();
        else CursorLockController.ReleaseGameplayLock();
    }
}
