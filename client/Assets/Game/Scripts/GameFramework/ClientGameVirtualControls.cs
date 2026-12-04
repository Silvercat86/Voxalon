using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Base for Unity UI controls that feed virtual values into product actions.</summary>
public interface IClientGameInputControl
{
    void BindInput(IClientGameInputService inputService);
    void UnbindInput();
}

public abstract class ClientGameVirtualControl : MonoBehaviour, IClientGameInputControl
{
    protected IClientGameInputService InputService { get; private set; }

    public void BindInput(IClientGameInputService inputService) => InputService = inputService;

    public void UnbindInput()
    {
        InputService?.ClearVirtualInput(this);
        InputService = null;
    }

    protected bool CanDriveAction(string actionPath)
        => InputService != null &&
           (!actionPath.StartsWith("Gameplay/", System.StringComparison.OrdinalIgnoreCase) || InputService.GameplayEnabled);

    protected virtual void OnDisable() => InputService?.ClearVirtualInput(this);
    protected virtual void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) InputService?.ClearVirtualInput(this);
    }
    protected virtual void OnDestroy() => UnbindInput();
}

/// <summary>Hold/tap action for touch controls and other pointer-driven Unity UI.</summary>
public sealed class ClientGameVirtualButton : ClientGameVirtualControl,
    IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
    [SerializeField] private string actionPath = "Gameplay/Primary";
    private int pointerId = int.MinValue;

    public void SetActionPath(string value) => actionPath = value;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (pointerId != int.MinValue || !CanDriveAction(actionPath)) return;
        pointerId = eventData.pointerId;
        InputService.SetVirtualButton(actionPath, this, true);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId != pointerId) return;
        Release();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId && !eventData.dragging) Release();
    }

    private void Release()
    {
        pointerId = int.MinValue;
        InputService?.SetVirtualButton(actionPath, this, false);
    }

    protected override void OnDisable()
    {
        pointerId = int.MinValue;
        base.OnDisable();
    }
}

/// <summary>Virtual two-axis control; map its action to character movement or genre-specific navigation.</summary>
public sealed class ClientGameVirtualStick : ClientGameVirtualControl,
    IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerExitHandler
{
    [SerializeField] private string actionPath = "Gameplay/Move";
    [SerializeField, Range(0f, .5f)] private float deadZone = .12f;
    private RectTransform rect;
    private int pointerId = int.MinValue;

    public void SetActionPath(string value) => actionPath = value;

    private void Awake()
    {
        rect = transform as RectTransform;
        if (rect == null) throw new System.InvalidOperationException("Virtual stick needs a RectTransform");
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (pointerId != int.MinValue || !CanDriveAction(actionPath)) return;
        pointerId = eventData.pointerId;
        UpdateValue(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId) UpdateValue(eventData);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId) Release();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId && !eventData.dragging) Release();
    }

    private void UpdateValue(PointerEventData eventData)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out Vector2 local)) return;
        Vector2 radius = rect.rect.size * .5f;
        Vector2 value = new Vector2(
            radius.x > 0f ? (local.x - rect.rect.center.x) / radius.x : 0f,
            radius.y > 0f ? (local.y - rect.rect.center.y) / radius.y : 0f);
        value = Vector2.ClampMagnitude(value, 1f);
        float magnitude = value.magnitude;
        value = magnitude <= deadZone ? Vector2.zero : value.normalized * Mathf.InverseLerp(deadZone, 1f, magnitude);
        InputService?.SetVirtualVector2(actionPath, this, value);
    }

    private void Release()
    {
        pointerId = int.MinValue;
        InputService?.SetVirtualVector2(actionPath, this, Vector2.zero);
    }

    protected override void OnDisable()
    {
        pointerId = int.MinValue;
        base.OnDisable();
    }
}

/// <summary>Pointer-drag look/aim surface; works with touch and mouse pointer events.</summary>
public sealed class ClientGameVirtualLook : ClientGameVirtualControl,
    IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerExitHandler
{
    [SerializeField] private string actionPath = "Gameplay/Look";
    [SerializeField, Min(0f)] private float sensitivity = .02f;
    private int pointerId = int.MinValue;

    public void SetActionPath(string value) => actionPath = value;
    public void SetSensitivity(float value) => sensitivity = Mathf.Max(0f, value);

    public void OnPointerDown(PointerEventData eventData)
    {
        if (pointerId == int.MinValue && CanDriveAction(actionPath))
            pointerId = eventData.pointerId;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId)
            InputService?.AddVirtualDelta(actionPath, this, eventData.delta * sensitivity);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId) pointerId = int.MinValue;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (eventData.pointerId == pointerId && !eventData.dragging) pointerId = int.MinValue;
    }

    protected override void OnDisable()
    {
        pointerId = int.MinValue;
        base.OnDisable();
    }
}

/// <summary>Tap-only virtual action used for touch controls without a hold phase.</summary>
public sealed class ClientGameVirtualTap : ClientGameVirtualControl, IPointerClickHandler
{
    [SerializeField] private string actionPath = "Gameplay/Interact";

    public void SetActionPath(string value) => actionPath = value;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!CanDriveAction(actionPath)) return;
        InputService.SetVirtualButton(actionPath, this, true);
        InputService.SetVirtualButton(actionPath, this, false);
    }
}
