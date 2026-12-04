using UnityEngine;

public class Firerotate : MonoBehaviour
{
    // Start is called before the first frame update
    public new Transform camera;
    public bool error = false;
    void Start()
    {
        if (camera == null && Camera.main != null)
            camera = Camera.main.transform;
        error = camera == null;
    }

    // Update is called once per frame
    void Update()
    {
        if (!error)
        {
            // transform.LookAt(camera);
            try
            {
                Quaternion rot = camera.rotation;
                rot.x = transform.rotation.x;
                rot.z = transform.rotation.z;
                rot.y = camera.rotation.y;
                transform.rotation = rot;
                // transform.rotation = camera.transform.rotation;

            }
            catch
            {
                error = true;
            }
        }
    }
}
