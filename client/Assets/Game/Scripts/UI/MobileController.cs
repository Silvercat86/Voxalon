using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System;

public class MobileController : MonoBehaviour, IDragHandler, IPointerUpHandler, IPointerDownHandler
{
    private const int NoPointer = int.MinValue;
    public event Action<Vector2> Changed;
    private Image joystickBG;
    [SerializeField]
    private Image joystick;
    private Vector2 inputVector;
    private int pointerId = NoPointer;

    private void Start()
    {
        CacheImages();
    }

    private void CacheImages()
    {
        if (joystickBG == null) joystickBG = GetComponent<Image>();
        if (joystick == null && transform.childCount > 0)
            joystick = transform.GetChild(0).GetComponent<Image>();
    }

    public virtual void OnDrag(PointerEventData ped)
    {
        if (ped.pointerId == pointerId) UpdateInput(ped);
    }

    public virtual void OnPointerDown(PointerEventData ped)
    {
        if (pointerId != NoPointer || ped.button != PointerEventData.InputButton.Left) return;
        pointerId = ped.pointerId;
        UpdateInput(ped);
    }

    public virtual void OnPointerUp(PointerEventData ped)
    {
        if (ped.pointerId == pointerId) ResetInput();
    }

    private void UpdateInput(PointerEventData ped)
    {
        CacheImages();
        if (joystickBG == null || joystick == null) return;
        RectTransform area = joystickBG.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                area, ped.position, ped.pressEventCamera, out Vector2 localPoint)) return;

        Rect bounds = area.rect;
        float radius = Mathf.Min(bounds.width, bounds.height) * .5f;
        if (radius <= 0f) return;
        inputVector = Vector2.ClampMagnitude((localPoint - bounds.center) / radius, 1f);
        joystick.rectTransform.anchoredPosition = inputVector * radius;
        Changed?.Invoke(inputVector);
    }

    private void OnDisable() => ResetInput();

    private void ResetInput()
    {
        pointerId = NoPointer;
        inputVector = Vector2.zero;
        if (joystick != null) joystick.rectTransform.anchoredPosition = Vector2.zero;
        Changed?.Invoke(inputVector);
    }

    public float Horizontal()
    {
        if (inputVector.x != 0) return inputVector.x;
        else return Input.GetAxis("Horizontal");
    }


    public float Vertical()
    {
        if (inputVector.y != 0) return inputVector.y;
        else return Input.GetAxis("Vertical");
    }
}
