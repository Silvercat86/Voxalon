using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Lets the local workspace inspect and adjust the generated crafting UI in Play Mode.</summary>
[InitializeOnLoad]
public static class CraftingLayoutLiveBridge
{
    private const string RequestRelativePath = "Temp/CraftingLayoutRequest.json";
    private const string ResultRelativePath = "Temp/CraftingLayoutResult.json";
    private const string ScreenshotRelativePath = "Temp/CraftingLayoutScreenshot.png";
    private static double nextPollTime;

    [Serializable]
    private sealed class Request
    {
        public string id;
        public string operation;
        public string target;
        public bool setPosition;
        public bool setSize;
        public float x;
        public float y;
        public float width;
        public float height;
        public bool screenshot;
    }

    [Serializable]
    private sealed class ElementState
    {
        public string name;
        public bool active;
        public float x;
        public float y;
        public float width;
        public float height;
    }

    [Serializable]
    private sealed class Result
    {
        public string requestId;
        public string status;
        public string message;
        public ElementState[] elements;
        public string screenshotPath;
    }

    private static readonly string[] ElementNames =
    {
        "window", "details", "header", "selectedSlot", "nextSlot",
        "previousButton", "nextButton", "itemName", "ingredients", "craftButton"
    };

    static CraftingLayoutLiveBridge()
    {
        EditorApplication.update += Poll;
    }

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPollTime || EditorApplication.isCompiling ||
            EditorApplication.isUpdating || !File.Exists(RequestPath))
            return;
        nextPollTime = EditorApplication.timeSinceStartup + .2;

        Request request = null;
        Result result = new Result();
        try
        {
            request = JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath));
            result.requestId = request?.id;
            if (request == null || string.IsNullOrWhiteSpace(request.id))
                throw new InvalidDataException("Request id is missing.");
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("Unity is not in Play Mode.");

            CraftingTradeView view = UnityEngine.Object.FindAnyObjectByType<CraftingTradeView>(
                FindObjectsInactive.Include);
            if (view == null)
                throw new InvalidOperationException("CraftingTradeView is not present in the running scene.");

            if (request.operation == "set")
            {
                RectTransform target = FindElement(view, request.target);
                if (target == null)
                    throw new InvalidOperationException("Crafting UI element was not found: " + request.target);
                if (request.setPosition)
                    target.anchoredPosition = new Vector2(request.x, request.y);
                if (request.setSize)
                    target.sizeDelta = new Vector2(request.width, request.height);
            }
            else if (request.operation != "snapshot")
            {
                throw new InvalidOperationException("Unsupported operation: " + request.operation);
            }

            result.status = "ok";
            result.elements = new ElementState[ElementNames.Length];
            for (int index = 0; index < ElementNames.Length; index++)
            {
                string name = ElementNames[index];
                RectTransform element = FindElement(view, name);
                if (element == null) continue;
                result.elements[index] = new ElementState
                {
                    name = name,
                    active = element.gameObject.activeInHierarchy,
                    x = element.anchoredPosition.x,
                    y = element.anchoredPosition.y,
                    width = element.rect.width,
                    height = element.rect.height
                };
            }

            if (request.screenshot)
            {
                ScreenCapture.CaptureScreenshot(ScreenshotPath);
                result.screenshotPath = ScreenshotPath;
            }
        }
        catch (Exception exception)
        {
            result.status = "error";
            result.message = exception.Message;
        }
        finally
        {
            File.Delete(RequestPath);
            WriteResult(result);
        }
    }

    private static RectTransform FindElement(CraftingTradeView view, string name)
    {
        const string window = "CraftingTradeScreen";
        const string details = window + "/RecipeDetails";
        const string header = details + "/SelectedRecipeHeader";
        string path;
        switch (name)
        {
            case "window": path = window; break;
            case "details": path = details; break;
            case "header": path = header; break;
            case "selectedSlot": path = header + "/SelectedResultCell"; break;
            case "nextSlot": path = header + "/NextResultCell"; break;
            case "previousButton": path = header + "/PreviousRecipeVariant"; break;
            case "nextButton": path = header + "/NextRecipeVariant"; break;
            case "itemName": path = header + "/SelectedTitle"; break;
            case "ingredients": path = details + "/RequiredItems"; break;
            case "craftButton": path = details + "/Craft"; break;
            default: return null;
        }
        return view.transform.Find(path) as RectTransform;
    }

    private static void WriteResult(Result result)
    {
        string temporaryPath = ResultPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonUtility.ToJson(result, true));
        if (File.Exists(ResultPath)) File.Delete(ResultPath);
        File.Move(temporaryPath, ResultPath);
    }

    private static string ProjectPath => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
    private static string RequestPath => Path.Combine(ProjectPath, RequestRelativePath);
    private static string ResultPath => Path.Combine(ProjectPath, ResultRelativePath);
    private static string ScreenshotPath => Path.Combine(ProjectPath, ScreenshotRelativePath);
}
