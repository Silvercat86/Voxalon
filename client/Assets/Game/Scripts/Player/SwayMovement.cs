using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections;

public class SwayMovement : MonoBehaviour
{
    public float Amount = 0.05f;
    public float MaxAmount = 0.1f;
    public float SmoothAmount = 10f;

    // Параметры для встряски при стрельбе/ударе
    public float recoilAmount = 0.1f;
    public float recoilDuration = 0.1f;

    private Vector3 _initialPosition;
    private Player _player;
    public GameObject arrowf;
    public GameObject arrowenablebow;

    private Vector3 recoilOffset = Vector3.zero;

    void Start()
    {
        _player = GetComponentInParent<Player>();
    }

    void Awake()
    {
        _initialPosition = transform.localPosition;
    }

    void OnEnable()
    {
        transform.localPosition = _initialPosition;
    }

    public void shootarrow()
    {
        Ray ray = Camera.main.ScreenPointToRay(new Vector3(Screen.width / 2, Screen.height / 2, 0));
        Vector3 spawnOffset = ray.direction * 0.5f + Camera.main.transform.up * -0.532f + Camera.main.transform.right * 0.031f;
        Vector3 spawnPos = ray.origin + spawnOffset;
        Instantiate(arrowf, spawnPos, Quaternion.LookRotation(ray.direction) * Quaternion.Euler(0, 270, 0));

        // Добавляем эффект отдачи при стрельбе
        StartCoroutine(ApplyRecoil());
    }

    IEnumerator ApplyRecoil()
    {
        float elapsed = 0;
        Vector3 startPos = recoilOffset;
        Vector3 targetRecoil = new Vector3(Random.Range(-recoilAmount, recoilAmount),
                                           Random.Range(-recoilAmount, recoilAmount),
                                           0);

        while (elapsed < recoilDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / recoilDuration;
            recoilOffset = Vector3.Lerp(startPos, targetRecoil, t);
            yield return null;
        }

        // Возврат в исходное положение
        elapsed = 0;
        startPos = recoilOffset;
        while (elapsed < recoilDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / recoilDuration;
            recoilOffset = Vector3.Lerp(startPos, Vector3.zero, t);
            yield return null;
        }

        recoilOffset = Vector3.zero;
    }

    void Update()
    {
        if (_player != null && ClientCloudPlayerPrefs.GetFloat("SoundCreaperInput", 0) == 0 && !_player.IsDead)
        {
            // Базовое движение от мыши
            float movementX = Input.GetAxis("Mouse X") * Amount;
            float movementY = Input.GetAxis("Mouse Y") * Amount;
            movementX = Mathf.Clamp(movementX, -MaxAmount, MaxAmount);
            movementY = Mathf.Clamp(movementY, -MaxAmount, MaxAmount);

            Vector3 targetPos = new Vector3(movementX, movementY, 0);

            // Добавляем эффект отдачи если есть
            Vector3 finalPos = targetPos + recoilOffset + _initialPosition;

            transform.localPosition = Vector3.Lerp(transform.localPosition, finalPos, Time.deltaTime * SmoothAmount);
        }
    }

    public void arrowenable()
    {
        arrowenablebow.SetActive(true);
    }

    public void arrowdisable()
    {
        arrowenablebow.SetActive(false);
    }
}
