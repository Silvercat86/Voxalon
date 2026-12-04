using UnityEngine;
using UnityEngine.UI;
public class MouseLook : MonoBehaviour
{
    public RotationAxes axes = RotationAxes.MouseXAndY;
    public float sensitivityX = 15F;
    public float sensitivityY = 15F;
    public float setsensitiv = 1F;
    public float minimumX = -360F;
    public float maximumX = 360F;
    public float minimumY = -180F;
    public float maximumY = 180F;
    float rotationX;
    float rotationY;
    Quaternion originalCameraRotation;
    Quaternion originalPlayerRotation;
    public Vector2 LookAxis;
    public bool device;
    private Player _player;

    void Start()
    {
      
        _player = GetComponent<Player>();
        originalCameraRotation = Camera.main.transform.localRotation;
        originalPlayerRotation = transform.localRotation;

        
    }

    void OnEnable()
    {
        ProductSettings.SensitivityChanged += ApplySensitivity;
        setsensitivity();
    }

    void OnDisable()
    {
        ProductSettings.SensitivityChanged -= ApplySensitivity;
    }

   
    public void NewsliderValue()
    {
        
        
    
            ProductSettings.Sensitivity = setsensitiv;
    }

    public void setsensitivity()
    {
        ApplySensitivity(ProductSettings.Sensitivity);
    }

    private void ApplySensitivity(float value)
    {
        sensitivityX = value;
        sensitivityY = value;
    }

    
    public Transform playerBody;

    void Update()
    {
            Vector2 touchLook = LookAxis;
            LookAxis = Vector2.zero;
            if (!device && Cursor.lockState != CursorLockMode.Locked)
            {
                return;
            }

        
            if (_player.IsDead)
            {
                return;
            }


            
            if (axes == RotationAxes.MouseXAndY)
            {
                if (device)
                {
                    rotationX += touchLook.x * sensitivityX;

                }
                if (!device)
                {
                    rotationX += Input.GetAxis("Mouse X") * sensitivityX;
                }
                if (!device)
                {
                    rotationY += Input.GetAxis("Mouse Y") * sensitivityY;
                }
                if (device)
                {
                    rotationY += touchLook.y * sensitivityY;
                }
                rotationX = ClampAngle(rotationX, minimumX, maximumX);
                rotationY = ClampAngle(rotationY, minimumY, maximumY);
                Quaternion xQuaternion = Quaternion.AngleAxis(rotationX, Vector3.up);
                Quaternion yQuaternion = Quaternion.AngleAxis(rotationY, -Vector3.right);
                transform.localRotation = originalPlayerRotation * xQuaternion;
                Camera.main.transform.localRotation = originalCameraRotation * yQuaternion;
            }
            else if (axes == RotationAxes.MouseX)
            {
                if (!device)
                {
                    rotationX += Input.GetAxis("Mouse X") * sensitivityX;
                }
                if (device)
                {
                    rotationX += touchLook.x * sensitivityX;
                }
                rotationX = ClampAngle(rotationX, minimumX, maximumX);
                Quaternion xQuaternion = Quaternion.AngleAxis(rotationX, Vector3.up);
                transform.localRotation = originalPlayerRotation * xQuaternion;
            }
            else
            {
                if (!device)
                {
                    rotationY += Input.GetAxis("Mouse Y") * sensitivityY;
                }
                if (device)
                {
                    rotationY += touchLook.y * sensitivityY;
                }
                rotationY = ClampAngle(rotationY, minimumY, maximumY);
                Quaternion yQuaternion = Quaternion.AngleAxis(-rotationY, Vector3.right);
                Camera.main.transform.localRotation = originalCameraRotation * yQuaternion;
            }



    }
        

    

    private float ClampAngle(float angle, float min, float max)
    {
        if (angle < -360F)
        {
            angle += 360F;
        }
        if (angle > 360F)
        {
            angle -= 360F;
        }

        return Mathf.Clamp(angle, min, max);
    }
}

public enum RotationAxes
{
    MouseXAndY = 0,
    MouseX = 1,
    MouseY = 2
}
