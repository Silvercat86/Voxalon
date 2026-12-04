using UnityEngine;

public sealed class CursorLockController : MonoBehaviour
{
    private static CursorLockController instance;
    private static bool touchMode;
    private bool wantsGameplayLock;

    public static void SetTouchMode(bool enabled)
    {
        touchMode = enabled;
        if (enabled) ReleaseGameplayLock();
    }

    public static void RequestGameplayLock()
    {
        if (touchMode) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        EnsureInstance().wantsGameplayLock = true;
        // A button click that closes a game UI is a browser user gesture, so try to
        // regain the pointer lock immediately. Update keeps the click fallback for
        // browsers that reject a keyboard-initiated request.
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
#else
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
#endif
    }

    public static void ReleaseGameplayLock()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        EnsureInstance().wantsGameplayLock = false;
#endif
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private static CursorLockController EnsureInstance()
    {
        if (instance != null)
            return instance;

        instance = FindAnyObjectByType<CursorLockController>();
        if (instance == null)
        {
            var controllerObject = new GameObject("CursorLockController");
            instance = controllerObject.AddComponent<CursorLockController>();
            DontDestroyOnLoad(controllerObject);
        }

        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
    }

    private void Update()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (!wantsGameplayLock || Cursor.lockState == CursorLockMode.Locked)
            return;

        if (!Input.GetMouseButtonDown(0))
            return;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
#endif
    }
}
