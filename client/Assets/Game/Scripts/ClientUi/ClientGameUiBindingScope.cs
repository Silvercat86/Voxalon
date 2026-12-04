using System;
using System.Collections.Generic;

/// <summary>Owns UI subscriptions and releases them when a view closes.</summary>
public sealed class ClientGameUiBindingScope : IDisposable
{
    private readonly List<Action> releases = new List<Action>();
    private bool disposed;

    public void Bind(Action subscribe, Action unsubscribe)
    {
        if (disposed) throw new ObjectDisposedException(nameof(ClientGameUiBindingScope));
        if (subscribe == null) throw new ArgumentNullException(nameof(subscribe));
        if (unsubscribe == null) throw new ArgumentNullException(nameof(unsubscribe));
        subscribe();
        releases.Add(unsubscribe);
    }

    public void Track(Action release)
    {
        if (disposed) throw new ObjectDisposedException(nameof(ClientGameUiBindingScope));
        releases.Add(release ?? throw new ArgumentNullException(nameof(release)));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        for (int index = releases.Count - 1; index >= 0; index--)
        {
            try { releases[index](); }
            catch (Exception exception) { UnityEngine.Debug.LogException(exception); }
        }
        releases.Clear();
    }
}
