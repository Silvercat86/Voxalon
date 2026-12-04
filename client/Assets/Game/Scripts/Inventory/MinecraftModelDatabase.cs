using System;
using System.Collections.Generic;
using UnityEngine;

public static class MinecraftModelDatabase
{
    [Serializable] public sealed class Database
    {
        public int format;
        public string minecraftVersion;
        public Model[] models;
    }

    [Serializable] public sealed class Model
    {
        public int itemId;
        public string resource;
        public string resolvedParent;
        public string guiLight;
        public bool generated;
        public string[] textureKeys;
        public string[] textureValues;
        public Element[] elements;
        public Display gui;
        public Display firstPersonRight;
        public Display firstPersonLeft;
        public Display thirdPersonRight;
        public Display thirdPersonLeft;
        public Display ground;
        public Display fixedDisplay;

        public string Texture(string key)
        {
            if (textureKeys == null || textureValues == null) return "";
            int count = Mathf.Min(textureKeys.Length, textureValues.Length);
            for (int index = 0; index < count; index++)
                if (string.Equals(textureKeys[index], key, StringComparison.OrdinalIgnoreCase))
                    return textureValues[index];
            return "";
        }
    }

    [Serializable] public sealed class Display
    {
        public Vector3 rotation;
        public Vector3 translation;
        public Vector3 scale = Vector3.one;
    }

    [Serializable] public sealed class Element
    {
        public Vector3 from;
        public Vector3 to;
        public bool shade = true;
        public ElementRotation rotation;
        public Face[] faces;
    }

    [Serializable] public sealed class ElementRotation
    {
        public Vector3 origin = new Vector3(8f, 8f, 8f);
        public string axis;
        public float angle;
        public bool rescale;
    }

    [Serializable] public sealed class Face
    {
        public string direction;
        public string texture;
        public Vector4 uv;
        public int rotation;
        public int tintIndex = -1;
        public string cullface;
    }

    private static Dictionary<int, Model> models;

    public static bool TryGet(Items item, out Model model)
    {
        EnsureLoaded();
        return models.TryGetValue((int)item, out model);
    }

    public static IEnumerable<Model> All
    {
        get { EnsureLoaded(); return models.Values; }
    }

    public static bool IsAvailable
    {
        get { EnsureLoaded(); return models.Count > 0; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => models = null;

    private static void EnsureLoaded()
    {
        if (models != null) return;
        models = new Dictionary<int, Model>();
        TextAsset asset = GameContent.Load<TextAsset>("Content/Baked/active-models");
        if (asset == null) return;
        Database database = JsonUtility.FromJson<Database>(asset.text);
        if (database == null || database.format != 2)
        {
            Debug.LogError($"Minecraft model database has unsupported format {database?.format ?? 0}; reimport the resource pack");
            return;
        }
        if (database.models == null) return;
        foreach (Model model in database.models)
            if (model != null) models[model.itemId] = model;
    }
}
