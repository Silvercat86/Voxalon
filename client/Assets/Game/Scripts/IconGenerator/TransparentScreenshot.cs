using System.IO;
using UnityEngine;
using UnityEngine.UI;


public class TransparentScreenshot : MonoBehaviour
{
    public Camera cam;

    // Путь для сохранения относительно корня проекта
    private string screenshotsFolder = "Textures/Icons";


    [ContextMenu("Test")]
    public void Test()
    {
        TakeScreenshotFromInspector("AAAAAAAAAAAA");
    }


    [ContextMenu("Take Transparent Screenshot")]
    public void TakeScreenshotFromInspector(string name)
    {
        Debug.Log("SSSSSSSSS");
        if (cam == null)
        {
            Debug.LogError("Camera not assigned!");
            return;
        }

        int width = 100;
        int height = 100;

        // Создаем RenderTexture с альфа-каналом
        RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        rt.Create();

        cam.targetTexture = rt;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0, 0, 0, 0); // прозрачный фон

        cam.Render();

        RenderTexture.active = rt;

        Texture2D screenshot = new Texture2D(width, height, TextureFormat.ARGB32, false);
        screenshot.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        screenshot.Apply();

        RenderTexture.active = null;
        cam.targetTexture = null;
        rt.Release();

        // Создаем папку Screenshots в корне проекта, если нет
        string folderPath = Path.Combine(Application.dataPath, screenshotsFolder);
        if (!Directory.Exists(folderPath))
        {
            Directory.CreateDirectory(folderPath);
        }

        // Имя файла с датой и временем для уникальности
        string fileName = $"{name}.png";
        string fullPath = Path.Combine(folderPath, fileName);

        byte[] pngData = screenshot.EncodeToPNG();
        if (pngData != null)
        {
            File.WriteAllBytes(fullPath, pngData);
            Debug.Log($"Screenshot saved: {fullPath}");
        }
        else
        {
            Debug.LogError("Failed to encode PNG.");
        }
    }
}
