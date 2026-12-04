using System;
using UnityEngine;

/// <summary>
/// Locates the owning Game.UI runtime and creates a Unity-native custom element through it.
/// Product views should use CreatePrimitive for standard controls and this factory only when
/// they need a bespoke component or Unity-specific interaction behavior.
/// </summary>
public static class ClientGameUiElementFactory
{
    public static GameObject Create(Transform parent, string id, params Type[] components)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        IClientGameUiService service = null;
        MonoBehaviour[] owners = parent.GetComponentsInParent<MonoBehaviour>(true);
        for (int i = 0; i < owners.Length; i++)
            if (owners[i] is IClientGameUiService candidate)
            {
                service = candidate;
                break;
            }
        if (service == null)
            throw new InvalidOperationException("UI element parent is not owned by a ClientGameUiService: " + id);
        return service.CreateNativeElement(parent, id, components);
    }
}
