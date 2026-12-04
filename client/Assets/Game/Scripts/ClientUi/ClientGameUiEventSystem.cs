using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Creates the shared Unity EventSystem and lets the host game select its input module.</summary>
public static class ClientGameUiEventSystem
{
    public static EventSystem Ensure(Action<EventSystem> configureInput = null)
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
            eventSystem = new GameObject("RuntimeEventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
        configureInput?.Invoke(eventSystem);
        return eventSystem;
    }
}
