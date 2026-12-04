using System;

public static class GameSession
{
    public static IGameSession Current { get; private set; }

    public static void Set(IGameSession session)
    {
        if (ReferenceEquals(Current, session))
            return;

        if (Current is IDisposable disposable)
            disposable.Dispose();
        Current = session ?? throw new ArgumentNullException(nameof(session));
    }

    public static void Clear()
    {
        if (Current is IDisposable disposable)
            disposable.Dispose();
        Current = null;
    }
}
