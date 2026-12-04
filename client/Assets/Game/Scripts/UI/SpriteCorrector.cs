using UnityEngine;
using UnityEngine.UI;

public class SpriteCorrector : MonoBehaviour
{
    [ContextMenu("Set Pixels Per Unit to 1")]
    void SetAllSlicedImagesPPU()
    {
        Image[] images = GetComponentsInChildren<Image>(true); // true включает неактивные

        foreach (Image image in images)
        {
            if (image.type == Image.Type.Sliced)
            {
                image.pixelsPerUnitMultiplier = 1f;
            }
        }

        Debug.Log("Готово: установлен pixelsPerUnitMultiplier = 1 для всех Sliced Image");
    }
}
