#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

public static class MinecraftModelMetadataBaker
{
    private const string DefaultCacheRoot = "ResourcePackCache";
    private const string DefaultContentRoot = "Assets/Game/ContentPacks/VoxelClient/Content";

    [Serializable] private sealed class Database
    {
        public int format = 2;
        public string minecraftVersion = "1.16.5";
        public Model[] models;
    }

    [Serializable] private sealed class Model
    {
        public int itemId;
        public string resource;
        public string resolvedParent;
        public string guiLight = "side";
        public bool generated;
        public string[] textureKeys;
        public string[] textureValues;
        public Element[] elements;
        public Display gui = Display.Identity();
        public Display firstPersonRight = Display.Identity();
        public Display firstPersonLeft = Display.Identity();
        public Display thirdPersonRight = Display.Identity();
        public Display thirdPersonLeft = Display.Identity();
        public Display ground = Display.Identity();
        public Display fixedDisplay = Display.Identity();
    }

    [Serializable] private sealed class Element
    {
        public Vector3 from;
        public Vector3 to;
        public bool shade = true;
        public ElementRotation rotation;
        public Face[] faces;
    }

    [Serializable] private sealed class ElementRotation
    {
        public Vector3 origin = new Vector3(8f, 8f, 8f);
        public string axis;
        public float angle;
        public bool rescale;
    }

    [Serializable] private sealed class Face
    {
        public string direction;
        public string texture;
        public Vector4 uv;
        public int rotation;
        public int tintIndex = -1;
        public string cullface;
    }

    [Serializable] private sealed class Display
    {
        public Vector3 rotation;
        public Vector3 translation;
        public Vector3 scale;
        public static Display Identity() => new Display { scale = Vector3.one };
        public Display Copy() => new Display { rotation = rotation, translation = translation, scale = scale };
    }

    private sealed class Resolved
    {
        public string Parent = "";
        public string GuiLight = "side";
        public bool Generated;
        public readonly Dictionary<string, Display> Displays = new Dictionary<string, Display>();
        public readonly Dictionary<string, string> Textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<Element> Elements = new List<Element>();
    }

    private static readonly Regex ParentRegex = new Regex("\\\"parent\\\"\\s*:\\s*\\\"([^\\\"]+)\\\"", RegexOptions.Compiled);
    private static readonly Regex GuiLightRegex = new Regex("\\\"gui_light\\\"\\s*:\\s*\\\"([^\\\"]+)\\\"", RegexOptions.Compiled);
    public static IReadOnlyCollection<string> TextureDependencies { get; private set; } = Array.Empty<string>();

    [InitializeOnLoadMethod]
    private static void ScheduleOutdatedDatabaseRebuild()
    {
        EditorApplication.delayCall += RebuildOutdatedDatabase;
    }

    private static void RebuildOutdatedDatabase()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        string modelRoot = Absolute(DefaultCacheRoot + "/assets/minecraft/models");
        if (!Directory.Exists(modelRoot)) return;

        string output = Absolute(DefaultContentRoot + "/Baked/active-models.json");
        if (File.Exists(output))
        {
            string header = File.ReadAllText(output);
            if (Regex.IsMatch(header, "\\\"format\\\"\\s*:\\s*2(?:[,}])")) return;
        }

        try
        {
            int count = Bake(DefaultCacheRoot, DefaultContentRoot);
            AssetDatabase.ImportAsset("Assets/Game/ContentPacks/VoxelClient/Content/Baked/active-models.json",
                ImportAssetOptions.ForceSynchronousImport);
            GameContentCatalogBaker.BakeAll();
            Debug.Log($"Rebuilt outdated Minecraft model database: format 2, models {count}");
        }
        catch (Exception exception)
        {
            Debug.LogError("Failed to rebuild Minecraft model database: " + exception);
        }
    }

    public static int Bake(string cacheRoot, string contentRoot)
    {
        string cache = Absolute(cacheRoot + "/assets/minecraft/models");
        var resolvedCache = new Dictionary<string, Resolved>(StringComparer.OrdinalIgnoreCase);
        var records = new List<Model>();

        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            if (block.id == 0) continue;
            Add(records, resolvedCache, cache, block.id, "item/" + ResourceName(block.key));
        }
        foreach (ItemContentDefinition item in ContentCatalog.Document.items)
            Add(records, resolvedCache, cache, item.id, "item/" + ResourceName(item.key));

        var dependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Model model in records)
        {
            foreach (string texture in model.textureValues) AddDependency(dependencies, texture);
            foreach (Element element in model.elements)
                foreach (Face face in element.faces) AddDependency(dependencies, face.texture);
        }
        TextureDependencies = new List<string>(dependencies).AsReadOnly();

        string output = Absolute(contentRoot + "/Baked/active-models.json");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        string serialized = JsonUtility.ToJson(new Database { models = records.ToArray() }, false);
        if (!File.Exists(output) || !string.Equals(File.ReadAllText(output), serialized, StringComparison.Ordinal))
            File.WriteAllText(output, serialized);
        return records.Count;
    }

    private static void AddDependency(HashSet<string> dependencies, string texture)
    {
        const string prefix = "minecraft:";
        if (texture.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            dependencies.Add(texture.Substring(prefix.Length));
    }

    private static void Add(List<Model> records, Dictionary<string, Resolved> cache, string root, int id, string resource)
    {
        Resolved resolved = Resolve(root, resource, cache, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var model = new Model
        {
            itemId = id,
            resource = resource,
            resolvedParent = resolved.Parent,
            guiLight = resolved.GuiLight,
            generated = resolved.Generated
        };
        var textureKeys = new List<string>(resolved.Textures.Keys);
        textureKeys.Sort(StringComparer.Ordinal);
        model.textureKeys = textureKeys.ToArray();
        model.textureValues = new string[model.textureKeys.Length];
        for (int index = 0; index < model.textureKeys.Length; index++)
            model.textureValues[index] = ResolveTexture(resolved.Textures, resolved.Textures[model.textureKeys[index]]);
        model.elements = ResolveElements(resolved).ToArray();
        model.gui = Get(resolved, "gui");
        model.firstPersonRight = Get(resolved, "firstperson_righthand");
        model.firstPersonLeft = Get(resolved, "firstperson_lefthand");
        model.thirdPersonRight = Get(resolved, "thirdperson_righthand");
        model.thirdPersonLeft = Get(resolved, "thirdperson_lefthand");
        model.ground = Get(resolved, "ground");
        model.fixedDisplay = Get(resolved, "fixed");
        records.Add(model);
    }

    private static Display Get(Resolved resolved, string key) =>
        resolved.Displays.TryGetValue(key, out Display value) ? value.Copy() : Display.Identity();

    private static Resolved Resolve(string root, string resource, Dictionary<string, Resolved> cache, HashSet<string> stack)
    {
        resource = NormalizeResource(resource);
        if (cache.TryGetValue(resource, out Resolved cached)) return cached;
        if (!stack.Add(resource)) throw new InvalidDataException("Cyclic Minecraft model parent: " + resource);

        string file = Path.Combine(root, resource.Replace('/', Path.DirectorySeparatorChar) + ".json");
        if (!File.Exists(file))
        {
            var missing = new Resolved { Parent = resource, Generated = resource == "builtin/generated" };
            cache[resource] = missing;
            stack.Remove(resource);
            return missing;
        }

        string json = File.ReadAllText(file);
        Match parentMatch = ParentRegex.Match(json);
        string parent = parentMatch.Success ? NormalizeResource(parentMatch.Groups[1].Value) : "";
        Resolved result = string.IsNullOrEmpty(parent)
            ? new Resolved()
            : Clone(Resolve(root, parent, cache, stack));
        result.Parent = string.IsNullOrEmpty(parent) ? resource : parent;
        result.Generated |= parent == "builtin/generated";

        Match light = GuiLightRegex.Match(json);
        if (light.Success) result.GuiLight = light.Groups[1].Value;

        string texturesObject = ExtractObject(json, "textures");
        if (texturesObject != null)
        {
            foreach (Match texture in Regex.Matches(texturesObject, "\\\"([^\\\"]+)\\\"\\s*:\\s*\\\"([^\\\"]+)\\\""))
                result.Textures[texture.Groups[1].Value] = texture.Groups[2].Value;
        }

        string elementsArray = ExtractArray(json, "elements");
        if (elementsArray != null)
        {
            result.Elements.Clear();
            foreach (string elementObject in EnumerateObjects(elementsArray))
                result.Elements.Add(ParseElement(elementObject));
        }
        string displayObject = ExtractObject(json, "display");
        if (displayObject != null)
        {
            foreach (string context in new[] { "gui", "firstperson_righthand", "firstperson_lefthand",
                         "thirdperson_righthand", "thirdperson_lefthand", "ground", "fixed" })
            {
                string body = ExtractObject(displayObject, context);
                if (body == null) continue;
                Display inherited = result.Displays.TryGetValue(context, out Display old) ? old.Copy() : Display.Identity();
                inherited.rotation = ReadVector(body, "rotation", inherited.rotation);
                inherited.translation = ReadVector(body, "translation", inherited.translation);
                inherited.scale = ReadVector(body, "scale", inherited.scale);
                result.Displays[context] = inherited;
            }
        }

        cache[resource] = result;
        stack.Remove(resource);
        return result;
    }

    private static Resolved Clone(Resolved source)
    {
        var result = new Resolved { Parent = source.Parent, GuiLight = source.GuiLight, Generated = source.Generated };
        foreach (var pair in source.Displays) result.Displays[pair.Key] = pair.Value.Copy();
        foreach (var pair in source.Textures) result.Textures[pair.Key] = pair.Value;
        result.Elements.AddRange(source.Elements);
        return result;
    }

    private static Element ParseElement(string json)
    {
        var element = new Element
        {
            from = ReadVector(json, "from", Vector3.zero),
            to = ReadVector(json, "to", Vector3.one * 16f),
            shade = ReadBool(json, "shade", true)
        };

        string rotation = ExtractObject(json, "rotation");
        if (rotation != null)
        {
            element.rotation = new ElementRotation
            {
                origin = ReadVector(rotation, "origin", new Vector3(8f, 8f, 8f)),
                axis = ReadString(rotation, "axis", "y"),
                angle = ReadFloat(rotation, "angle", 0f),
                rescale = ReadBool(rotation, "rescale", false)
            };
        }

        var faces = new List<Face>();
        string facesObject = ExtractObject(json, "faces");
        if (facesObject != null)
        {
            foreach (string direction in new[] { "down", "up", "north", "south", "west", "east" })
            {
                string body = ExtractObject(facesObject, direction);
                if (body == null) continue;
                faces.Add(new Face
                {
                    direction = direction,
                    texture = ReadString(body, "texture", ""),
                    uv = ReadVector4(body, "uv", DefaultUv(direction, element.from, element.to)),
                    rotation = ReadInt(body, "rotation", 0),
                    tintIndex = ReadInt(body, "tintindex", -1),
                    cullface = ReadString(body, "cullface", "")
                });
            }
        }
        element.faces = faces.ToArray();
        return element;
    }

    private static List<Element> ResolveElements(Resolved resolved)
    {
        var output = new List<Element>(resolved.Elements.Count);
        foreach (Element source in resolved.Elements)
        {
            var faces = new Face[source.faces.Length];
            for (int index = 0; index < faces.Length; index++)
            {
                Face face = source.faces[index];
                faces[index] = new Face
                {
                    direction = face.direction,
                    texture = ResolveTexture(resolved.Textures, face.texture),
                    uv = face.uv,
                    rotation = face.rotation,
                    tintIndex = face.tintIndex,
                    cullface = face.cullface
                };
            }
            output.Add(new Element
            {
                from = source.from,
                to = source.to,
                shade = source.shade,
                rotation = source.rotation,
                faces = faces
            });
        }
        return output;
    }

    private static string ResolveTexture(Dictionary<string, string> textures, string value)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!string.IsNullOrEmpty(value) && value[0] == '#')
        {
            string key = value.Substring(1);
            if (!visited.Add(key) || !textures.TryGetValue(key, out value)) return "";
        }
        return string.IsNullOrEmpty(value) ? "" : "minecraft:" + NormalizeResource(value);
    }

    private static Vector4 DefaultUv(string direction, Vector3 from, Vector3 to)
    {
        switch (direction)
        {
            case "down": return new Vector4(from.x, 16f - to.z, to.x, 16f - from.z);
            case "up": return new Vector4(from.x, from.z, to.x, to.z);
            case "north": return new Vector4(16f - to.x, 16f - to.y, 16f - from.x, 16f - from.y);
            case "south": return new Vector4(from.x, 16f - to.y, to.x, 16f - from.y);
            case "west": return new Vector4(from.z, 16f - to.y, to.z, 16f - from.y);
            default: return new Vector4(16f - to.z, 16f - to.y, 16f - from.z, 16f - from.y);
        }
    }

    private static Vector3 ReadVector(string json, string property, Vector3 fallback)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:\\s*\\[([^]]+)\\]");
        if (!match.Success) return fallback;
        string[] values = match.Groups[1].Value.Split(',');
        if (values.Length != 3) return fallback;
        return new Vector3(Parse(values[0]), Parse(values[1]), Parse(values[2]));
    }

    private static float Parse(string value) => float.Parse(value.Trim(), CultureInfo.InvariantCulture);

    private static Vector4 ReadVector4(string json, string property, Vector4 fallback)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:\\s*\\[([^]]+)\\]");
        if (!match.Success) return fallback;
        string[] values = match.Groups[1].Value.Split(',');
        return values.Length == 4 ? new Vector4(Parse(values[0]), Parse(values[1]), Parse(values[2]), Parse(values[3])) : fallback;
    }

    private static string ReadString(string json, string property, string fallback)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:\\s*\\\"([^\\\"]*)\\\"");
        return match.Success ? match.Groups[1].Value : fallback;
    }

    private static float ReadFloat(string json, string property, float fallback)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)");
        return match.Success ? Parse(match.Groups[1].Value) : fallback;
    }

    private static int ReadInt(string json, string property, int fallback) =>
        Mathf.RoundToInt(ReadFloat(json, property, fallback));

    private static bool ReadBool(string json, string property, bool fallback)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:\\s*(true|false)");
        return match.Success ? string.Equals(match.Groups[1].Value, "true", StringComparison.Ordinal) : fallback;
    }

    private static string ExtractObject(string json, string property)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:");
        if (!match.Success) return null;
        int start = json.IndexOf('{', match.Index + match.Length);
        if (start < 0) return null;
        int depth = 0;
        bool quoted = false;
        for (int index = start; index < json.Length; index++)
        {
            char character = json[index];
            if (character == '"' && (index == 0 || json[index - 1] != '\\')) quoted = !quoted;
            if (quoted) continue;
            if (character == '{') depth++;
            else if (character == '}' && --depth == 0) return json.Substring(start, index - start + 1);
        }
        return null;
    }

    private static string ExtractArray(string json, string property)
    {
        Match match = Regex.Match(json, "\\\"" + property + "\\\"\\s*:");
        if (!match.Success) return null;
        int start = json.IndexOf('[', match.Index + match.Length);
        if (start < 0) return null;
        int depth = 0;
        bool quoted = false;
        for (int index = start; index < json.Length; index++)
        {
            char character = json[index];
            if (character == '"' && (index == 0 || json[index - 1] != '\\')) quoted = !quoted;
            if (quoted) continue;
            if (character == '[') depth++;
            else if (character == ']' && --depth == 0) return json.Substring(start, index - start + 1);
        }
        return null;
    }

    private static IEnumerable<string> EnumerateObjects(string json)
    {
        int start = -1;
        int depth = 0;
        bool quoted = false;
        for (int index = 0; index < json.Length; index++)
        {
            char character = json[index];
            if (character == '"' && (index == 0 || json[index - 1] != '\\')) quoted = !quoted;
            if (quoted) continue;
            if (character == '{')
            {
                if (depth++ == 0) start = index;
            }
            else if (character == '}' && --depth == 0 && start >= 0)
            {
                yield return json.Substring(start, index - start + 1);
                start = -1;
            }
        }
    }

    private static string NormalizeResource(string value)
    {
        if (value.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase)) value = value.Substring(10);
        return value.TrimStart('/');
    }

    private static string ResourceName(string key)
    {
        // Dynamite uses the vanilla TNT block and item model; the custom catalog key
        // has no corresponding minecraft:item/dynamite resource.
        if (string.Equals(key, "game:dynamite", StringComparison.Ordinal)) return "tnt";
        int colon = key.IndexOf(':');
        return colon >= 0 ? key.Substring(colon + 1) : key;
    }

    private static string Absolute(string path)
    {
        string root = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
        return Path.GetFullPath(Path.Combine(root, path));
    }
}
#endif
