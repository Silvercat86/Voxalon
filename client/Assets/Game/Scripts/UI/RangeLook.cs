using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class RangeLook : MonoBehaviour
{
    public Slider slidecamrange;
    public Camera maincam;
    public World _world;
    // Start is called before the first frame update
    void Start()
    {
        slidecamrange.value = ClientCloudPlayerPrefs.GetInt("camdist", 14);
        maincam.farClipPlane = ClientCloudPlayerPrefs.GetInt("camdist", 14) * 6;
    }

    public void changelook()
    {
        ClientCloudPlayerPrefs.SetInt("camdist", Mathf.RoundToInt(slidecamrange.value));
        maincam.farClipPlane = ClientCloudPlayerPrefs.GetInt("camdist", 14) * 6;
        float inverted = slidecamrange.maxValue - slidecamrange.value;
        if(inverted < 12)
        {
            inverted = 12;
        }
        _world.viewmodiferforSDistance = Mathf.RoundToInt((inverted / 6));
        ClientCloudPlayerPrefs.SetInt("viewmodiferforSDistance", Mathf.RoundToInt((inverted / 6)));
        ClientCloudPlayerPrefs.Save();
        ClientCloudPreferences.PreferencesChanged();
    }
    // Update is called once per frame
    void Update()
    {
        
      //  Debug.Log(_world.viewmodiferforSDistance);
    }
}
