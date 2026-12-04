using UnityEngine;
using UnityEngine.UI;
public class ShadowsToggleUI : MonoBehaviour
{
    [SerializeField] private Toggle toggle;
    private readonly ClientGameUiBindingScope bindings = new ClientGameUiBindingScope();

    private const string PrefKey = "gfx_ao_shadows"; // ��������� ����� ������

    private void Reset()
    {
        // ��������������� ���������� ��� ���������� �������
        if (!toggle) toggle = GetComponent<Toggle>();
    }

    private void Awake()
    {
        if (!toggle) toggle = GetComponent<Toggle>();

        // ������ ����������� �������� (�� ��������� ��������)
        
        
        bool on = ClientCloudPlayerPrefs.GetInt(PrefKey, 1) != 0;
        
        toggle.SetIsOnWithoutNotify(on);
    }

    private void Start()
    {
        // ����� �������� (���� ��� ��� �������� � ���������� �����)
      //  Apply(toggle.isOn, rebuildAll: true);

        // �������� �� ��������� UI
        bindings.Bind(() => toggle.onValueChanged.AddListener(OnValueChanged),
            () => toggle.onValueChanged.RemoveListener(OnValueChanged));
    }

    private void OnDestroy()
    {
        bindings.Dispose();
    }

    private void OnValueChanged(bool on)
    {
        Apply(on, rebuildAll: true);
    }

    // ����� ������������ � ��� ������� � ���������� (On Value Changed -> OnShadowsToggled)
    public void OnShadowsToggled(bool on) => Apply(on, rebuildAll: true);

    private static void Apply(bool on, bool rebuildAll)
    {
        // ������� AO �� Chunk.cs
        Chunk.SetAmbientOcclusion(on, rebuildAll);

        // ��������� ����� ������
        ClientCloudPlayerPrefs.SetInt(PrefKey, on ? 1 : 0);
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();
    }
}
