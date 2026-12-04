#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;

public sealed class MinecraftResourcePackImporter : EditorWindow
{
    private const string DefaultVanillaArchive = "ResourcePacks/Vanilla-1.16.5.jar";
    private const string DefaultOverlayArchive = "Assets/BareBones1.16.zip";
    private const string DefaultGuiArchive = "Assets/unique-dark-lite-1.16.5.zip";
    private const string ContentRoot = "Assets/Game/ContentPacks/VoxelClient/Content";
    private const string MinecraftDataRoot = ContentRoot + "/MinecraftData/assets/minecraft";
    private const string CacheRoot = "ResourcePackCache";
    private const string QueuedImportRequest = "Temp/MinecraftContentImport.request";
    private static readonly string[] EmptyEquipmentSlotTextures =
    {
        "empty_armor_slot_helmet", "empty_armor_slot_chestplate", "empty_armor_slot_leggings",
        "empty_armor_slot_boots", "empty_armor_slot_shield"
    };
    private string vanillaPath = DefaultVanillaArchive;
    private string overlayPath = DefaultOverlayArchive;
    private Vector2 scroll;
    private string result = "Выберите ZIP ресурспака Minecraft 1.16.x.";

    [MenuItem("Tools/Voxalon/Content/Resource Packs/Import Minecraft 1.16 Resource Pack")]
    private static void Open() => GetWindow<MinecraftResourcePackImporter>("Resource Pack Importer");

    [MenuItem("Tools/Voxalon/Content/Resource Packs/Reimport Bare Bones 1.16")]
    public static void ImportDefault()
    {
        var report = ImportLayered(DefaultVanillaArchive, DefaultOverlayArchive, DefaultGuiArchive);
        Debug.Log(report);
    }

    [InitializeOnLoadMethod]
    private static void RunQueuedImportAfterReload()
    {
        EditorApplication.update -= RunQueuedImportWhenIdle;
        EditorApplication.update += RunQueuedImportWhenIdle;
    }

    private static void RunQueuedImportWhenIdle()
    {
        if (!File.Exists(QueuedImportRequest))
        {
            EditorApplication.update -= RunQueuedImportWhenIdle;
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= RunQueuedImportWhenIdle;
        File.Delete(QueuedImportRequest);
        try
        {
            ImportDefault();
            Debug.Log("Queued Minecraft content import completed.");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Minecraft 1.16 Resource Pack", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Собирает слои vanilla → resource pack в локальный кэш, затем копирует в VoxelClient content pack " +
            "текстуры активного base-content.json, не перезаписывая неизменившиеся изображения. " +
            "Полный кэш не входит в WebGL-билд.",
            MessageType.Info);

        using (new EditorGUILayout.HorizontalScope())
        {
            vanillaPath = EditorGUILayout.TextField("Vanilla JAR", vanillaPath);
            if (GUILayout.Button("...", GUILayout.Width(32)))
            {
                var selected = EditorUtility.OpenFilePanel("Minecraft 1.16.5 client", Application.dataPath, "jar");
                if (!string.IsNullOrEmpty(selected)) vanillaPath = ToProjectPath(selected);
            }
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            overlayPath = EditorGUILayout.TextField("Resource pack", overlayPath);
            if (GUILayout.Button("...", GUILayout.Width(32)))
            {
                var selected = EditorUtility.OpenFilePanel("Minecraft resource pack", Application.dataPath, "zip");
                if (!string.IsNullOrEmpty(selected)) overlayPath = ToProjectPath(selected);
            }
        }

        using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(vanillaPath)))
        {
            if (GUILayout.Button("Build active WebGL content"))
            {
                try { result = ImportLayered(vanillaPath, overlayPath); }
                catch (Exception exception)
                {
                    result = "Ошибка: " + exception.Message;
                    Debug.LogException(exception);
                }
            }
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.TextArea(result, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
    }

    public static string Import(string zipPath)
        => ImportLayered(null, zipPath);

    public static string ImportLayered(string vanillaArchivePath, string overlayArchivePath)
        => ImportLayered(vanillaArchivePath, overlayArchivePath, null);

    public static string ImportLayered(string vanillaArchivePath, string overlayArchivePath, string guiArchivePath)
    {
        var imported = 0;
        var namespaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool completed = false;

        AssetDatabase.StartAssetEditing();
        try
        {
            ResetDirectory(CacheRoot);
            if (!string.IsNullOrWhiteSpace(vanillaArchivePath))
                imported += ExtractLayer(vanillaArchivePath, namespaces);
            if (!string.IsNullOrWhiteSpace(overlayArchivePath))
                imported += ExtractLayer(overlayArchivePath, namespaces);
            if (!string.IsNullOrWhiteSpace(guiArchivePath))
                imported += ExtractGuiLayer(guiArchivePath, namespaces);
            int bakedModels = MinecraftModelMetadataBaker.Bake(CacheRoot, ContentRoot);
            int active = SyncActiveContent();

            var message = $"Minecraft content built\nLayer files: {imported}\n" +
                          $"Active WebGL files: {active}\nBaked models: {bakedModels}\n" +
                          $"Namespaces: {string.Join(", ", namespaces.OrderBy(value => value))}\n" +
                          $"Full cache: {CacheRoot}\nActive content: {ContentRoot}";
            Debug.Log(message);
            completed = true;
            return message;
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureGuiPrimitiveImporters();
            if (completed) GameContentCatalogBaker.BakeAll();
        }

    }

    private static int ExtractGuiLayer(string archivePath, HashSet<string> namespaces)
    {
        string absolutePath = ToAbsolutePath(archivePath);
        if (!File.Exists(absolutePath)) throw new FileNotFoundException("GUI-ресурспак не найден", absolutePath);
        int imported = 0;
        using (var archive = ZipFile.OpenRead(absolutePath))
        {
            string root = FindPackRoot(archive);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string normalized = NormalizeEntry(entry.FullName);
                string relative = normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    ? normalized.Substring(root.Length) : normalized;
                bool minecraftGui = relative.StartsWith("assets/minecraft/textures/gui/", StringComparison.OrdinalIgnoreCase);
                bool themePrimitive = relative.Equals("assets/jei/textures/gui/gui_background.png", StringComparison.OrdinalIgnoreCase) ||
                                      relative.Equals("assets/jei/textures/gui/slot.png", StringComparison.OrdinalIgnoreCase);
                if (!minecraftGui && !themePrimitive) continue;
                if (!IsSafeRelativePath(relative)) throw new InvalidDataException("Небезопасный GUI-путь: " + relative);
                WriteEntry(entry, CacheRoot + "/" + relative);
                namespaces.Add(relative.Split('/')[1]);
                imported++;
            }
        }
        return imported;
    }

    private static int ExtractLayer(string archivePath, HashSet<string> namespaces)
    {
        string absolutePath = ToAbsolutePath(archivePath);
        if (!File.Exists(absolutePath)) throw new FileNotFoundException("Архив не найден", absolutePath);
        int imported = 0;
        using (var archive = ZipFile.OpenRead(absolutePath))
        {
            string root = FindPackRoot(archive);
            ZipArchiveEntry meta = FindEntry(archive, root + "pack.mcmeta");
            if (meta != null) ValidatePackFormat(ReadText(meta));
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string normalized = NormalizeEntry(entry.FullName);
                string prefix = root + "assets/";
                if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string relative = normalized.Substring(prefix.Length);
                int slash = relative.IndexOf('/');
                if (slash <= 0 || slash == relative.Length - 1) continue;
                string resourceNamespace = SanitizeSegment(relative.Substring(0, slash));
                string namespacePath = relative.Substring(slash + 1);
                if (!IsSafeRelativePath(namespacePath)) throw new InvalidDataException("Небезопасный путь: " + namespacePath);
                WriteEntry(entry, CacheRoot + "/assets/" + resourceNamespace + "/" + namespacePath);
                namespaces.Add(resourceNamespace);
                imported++;
            }
        }
        return imported;
    }

    private static int SyncActiveContent()
    {
        // Keep existing assets and their .meta files so unchanged images do not reimport.
        // CustomGui is user-owned and is never written by this importer.
        Directory.CreateDirectory(ToAbsolutePath(ContentRoot + "/Textures"));
        Directory.CreateDirectory(ToAbsolutePath(ContentRoot + "/Colormap"));
        Directory.CreateDirectory(ToAbsolutePath(ContentRoot + "/Gui/Default"));
        Directory.CreateDirectory(ToAbsolutePath(ContentRoot + "/Gui/UniqueDark"));
        Directory.CreateDirectory(ToAbsolutePath(ContentRoot + "/Gui/Hud"));
        int copied = 0;
        var blockTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
        {
            foreach (string texture in block.textures) if (texture != "air") blockTextures.Add(texture);
            if (block.upperTextures != null)
                foreach (string texture in block.upperTextures) if (!string.IsNullOrEmpty(texture)) blockTextures.Add(texture);
            if (block.overlays != null)
                foreach (string texture in block.overlays) if (!string.IsNullOrEmpty(texture)) blockTextures.Add(texture);
        }
        foreach (string texture in blockTextures)
            copied += CopyActive("textures/block/" + texture + ".png", "Textures/Block/" + texture + ".png");
        copied += BuildChestBlockTextures();
        var itemTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ItemContentDefinition item in ContentCatalog.Document.items) itemTextures.Add(item.icon);
        foreach (BlockContentDefinition block in ContentCatalog.Document.blocks)
            if (!string.IsNullOrEmpty(block.icon)) itemTextures.Add(block.icon);
        foreach (string texture in itemTextures)
            copied += CopyActive("textures/item/" + texture + ".png", "Textures/Item/" + texture + ".png");
        var armorMaterials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ItemContentDefinition item in ContentCatalog.Document.items)
            if (!string.IsNullOrWhiteSpace(item.armorMaterial)) armorMaterials.Add(item.armorMaterial);
        foreach (string armorMaterial in armorMaterials)
            for (int layer = 1; layer <= 2; layer++)
            {
                string armorTexture = armorMaterial + "_layer_" + layer;
                copied += CopyActive("textures/models/armor/" + armorTexture + ".png", "Textures/Armor/" + armorTexture + ".png");
            }
        foreach (string texture in MinecraftModelMetadataBaker.TextureDependencies)
        {
            if (texture.StartsWith("block/", StringComparison.OrdinalIgnoreCase))
            {
                string name = texture.Substring("block/".Length);
                if (blockTextures.Add(name)) copied += CopyActive("textures/block/" + name + ".png", "Textures/Block/" + name + ".png");
            }
            else if (texture.StartsWith("item/", StringComparison.OrdinalIgnoreCase))
            {
                string name = texture.Substring("item/".Length);
                if (itemTextures.Add(name)) copied += CopyActive("textures/item/" + name + ".png", "Textures/Item/" + name + ".png");
            }
        }
        copied += CopyActive("textures/colormap/grass.png", "Colormap/grass.png");
        copied += CopyActive("textures/colormap/foliage.png", "Colormap/foliage.png");
        copied += CopyActiveFromNamespace("jei", "textures/gui/gui_background.png", "Gui/UniqueDark/background.png");
        copied += CopyActiveFromNamespace("jei", "textures/gui/slot.png", "Gui/UniqueDark/slot.png");
        copied += CopyActive("textures/gui/widgets.png", "Gui/UniqueDark/widgets.png");
        copied += CopyActive("textures/gui/container/inventory.png", "Gui/UniqueDark/inventory.png");
        copied += BuildGuiPrimitives("UniqueDark", 80, 70);
        copied += CopyMinecraftData("textures/gui/widgets.png", "Gui/Default/widgets.png");
        copied += CopyMinecraftData("textures/gui/container/inventory.png", "Gui/Default/inventory.png");
        copied += CopyActive("textures/gui/container/furnace.png", "Gui/Default/furnace.png");
        copied += BuildGuiPrimitives("Default", 4, 3);
        foreach (string texture in EmptyEquipmentSlotTextures)
            copied += CopyActive("textures/item/" + texture + ".png", "Gui/Default/Primitives/" + texture + ".png");
        copied += BuildFurnaceGuiPrimitives();
        copied += CopyActive("textures/gui/icons.png", "Gui/Hud/icons.png");
        copied += BuildHudPrimitives();
        return copied;
    }

    private static int BuildHudPrimitives()
    {
        string sourcePath = ToAbsolutePath(ContentRoot + "/Gui/Hud/icons.png");
        if (!File.Exists(sourcePath)) return 0;
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!source.LoadImage(File.ReadAllBytes(sourcePath)))
            throw new InvalidDataException("Не удалось прочитать Minecraft GUI icons.png");

        string primitiveRoot = ToAbsolutePath(ContentRoot + "/Gui/Hud/Primitives");
        Directory.CreateDirectory(primitiveRoot);
        // Minecraft 1.16 HUD atlas: normal empty/full/half hearts, each 9x9 px.
        Texture2D empty = CropTopLeft(source, 16, 0, 9, 9);
        Texture2D full = CropTopLeft(source, 52, 0, 9, 9);
        Texture2D half = CropTopLeft(source, 61, 0, 9, 9);
        Texture2D armorEmpty = CropTopLeft(source, 16, 9, 9, 9);
        Texture2D armorHalf = CropTopLeft(source, 25, 9, 9, 9);
        Texture2D armorFull = CropTopLeft(source, 34, 9, 9, 9);
        // The active GUI pack keeps the colored full hunger state directly below
        // the empty state. Hunger deliberately has no half-state in this HUD.
        Texture2D hungerEmpty = CropTopLeft(source, 16, 27, 9, 9);
        Texture2D hungerFull = CropTopLeft(source, 16, 36, 9, 9);
        WriteFileIfChanged(Path.Combine(primitiveRoot, "heart_empty.png"), empty.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "heart_full.png"), full.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "heart_half.png"), half.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "armor_empty.png"), armorEmpty.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "armor_half.png"), armorHalf.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "armor_full.png"), armorFull.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "hunger_empty.png"), hungerEmpty.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "hunger_full.png"), hungerFull.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(empty);
        UnityEngine.Object.DestroyImmediate(full);
        UnityEngine.Object.DestroyImmediate(half);
        UnityEngine.Object.DestroyImmediate(armorEmpty);
        UnityEngine.Object.DestroyImmediate(armorHalf);
        UnityEngine.Object.DestroyImmediate(armorFull);
        UnityEngine.Object.DestroyImmediate(hungerEmpty);
        UnityEngine.Object.DestroyImmediate(hungerFull);
        UnityEngine.Object.DestroyImmediate(source);
        return 8;
    }

    private static int BuildFurnaceGuiPrimitives()
    {
        string sourcePath = ToAbsolutePath(ContentRoot + "/Gui/Default/furnace.png");
        if (!File.Exists(sourcePath)) return 0;
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!source.LoadImage(File.ReadAllBytes(sourcePath)))
            throw new InvalidDataException("Не удалось прочитать Minecraft furnace.png");
        string primitiveRoot = ToAbsolutePath(ContentRoot + "/Gui/Default/Primitives");
        Directory.CreateDirectory(primitiveRoot);
        // Vanilla 1.16 keeps these inside the 176x166 GUI. The active 256px pack
        // exports dedicated indicator sprites directly to the right of the GUI.
        bool hasDedicatedIndicators = source.width >= 200 && source.height >= 31;
        int flameX = hasDedicatedIndicators ? 176 : 56;
        int flameY = hasDedicatedIndicators ? 0 : 36;
        int arrowX = hasDedicatedIndicators ? 176 : 79;
        int arrowY = hasDedicatedIndicators ? 14 : 35;
        Color indicatorBackground = PixelTopLeft(source, flameX, flameY);
        Texture2D flame = CropTopLeft(source, flameX, flameY, 14, 14);
        Texture2D arrow = CropTopLeft(source, arrowX, arrowY, 24, 17);
        MakeColorTransparent(flame, indicatorBackground);
        MakeColorTransparent(arrow, PixelTopLeft(source, arrowX, arrowY));
        KeepArrowHighlight(arrow);
        WriteFileIfChanged(Path.Combine(primitiveRoot, "furnace_fire.png"), flame.EncodeToPNG());
        WriteFileIfChanged(Path.Combine(primitiveRoot, "furnace_arrow.png"), arrow.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(flame);
        UnityEngine.Object.DestroyImmediate(arrow);
        UnityEngine.Object.DestroyImmediate(source);
        return 2;
    }

    private static int BuildChestBlockTextures()
    {
        string sourcePath = ToAbsolutePath(CacheRoot + "/assets/minecraft/textures/entity/chest/normal.png");
        if (!File.Exists(sourcePath))
            sourcePath = ToAbsolutePath(MinecraftDataRoot + "/textures/entity/chest/normal.png");
        if (!File.Exists(sourcePath)) { Debug.LogWarning("Missing vanilla chest entity texture"); return 0; }
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!source.LoadImage(File.ReadAllBytes(sourcePath))) throw new InvalidDataException("Cannot read chest texture");
        string output = ToAbsolutePath(ContentRoot + "/Textures/Block");
        Directory.CreateDirectory(output);
        WriteChestFace(source, output, "chest_top.png", 14, 0, 14, 14);
        WriteChestFace(source, output, "chest_bottom.png", 28, 19, 14, 14);
        WriteChestCombinedFace(source, output, "chest_side.png", 0);
        WriteChestCombinedFace(source, output, "chest_front.png", 14);
        WriteChestCombinedFace(source, output, "chest_back.png", 42);
        UnityEngine.Object.DestroyImmediate(source);
        return 5;
    }

    private static void WriteChestCombinedFace(Texture2D source, string output, string name, int sourceX)
    {
        var face = new Texture2D(14, 16, TextureFormat.RGBA32, false);
        for (int row = 0; row < 16; row++)
        for (int column = 0; column < 14; column++)
        {
            int sourceY = row < 5 ? 14 + row : row == 5 ? 18 : 33 + row - 6;
            face.SetPixel(column, 15 - row, PixelTopLeft(source, sourceX + column, sourceY));
        }
        face.Apply(false, false);
        WriteScaled16(face, Path.Combine(output, name));
        UnityEngine.Object.DestroyImmediate(face);
    }

    private static void WriteChestFace(Texture2D source, string output, string name, int x, int y, int width, int height)
    {
        Texture2D face = CropTopLeft(source, x, y, width, height);
        WriteScaled16(face, Path.Combine(output, name));
        UnityEngine.Object.DestroyImmediate(face);
    }

    private static void WriteScaled16(Texture2D source, string path)
    {
        var result = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
            result.SetPixel(x, y, source.GetPixel(Mathf.Min(source.width - 1, x * source.width / 16),
                Mathf.Min(source.height - 1, y * source.height / 16)));
        result.filterMode = FilterMode.Point;
        result.Apply(false, false);
        WriteFileIfChanged(path, result.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(result);
    }

    private static int BuildGuiPrimitives(string themeName, int centerSourceX, int centerSourceY)
    {
        string sourcePath = ToAbsolutePath(ContentRoot + "/Gui/" + themeName + "/inventory.png");
        if (!File.Exists(sourcePath)) return 0;
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!source.LoadImage(File.ReadAllBytes(sourcePath)))
            throw new InvalidDataException("Не удалось прочитать GUI inventory.png");

        string primitiveRoot = ToAbsolutePath(ContentRoot + "/Gui/" + themeName + "/Primitives");
        Directory.CreateDirectory(primitiveRoot);
        Texture2D slot = CropTopLeft(source, 7, 83, 18, 18);
        WriteFileIfChanged(Path.Combine(primitiveRoot, "slot.png"), slot.EncodeToPNG());

        string widgetsPath = ToAbsolutePath(ContentRoot + "/Gui/" + themeName + "/widgets.png");
        Texture2D widgets = null;
        Texture2D selection = null;
        if (File.Exists(widgetsPath))
        {
            widgets = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!widgets.LoadImage(File.ReadAllBytes(widgetsPath)))
                throw new InvalidDataException("Не удалось прочитать GUI widgets.png");
            selection = CropTopLeft(widgets, 0, 22, 24, 24);
            WriteFileIfChanged(Path.Combine(primitiveRoot, "selection.png"), selection.EncodeToPNG());
            Texture2D toolbelt = BuildToolbeltTexture(widgets, 6);
            WriteFileIfChanged(Path.Combine(primitiveRoot, "toolbelt.png"), toolbelt.EncodeToPNG());
            Texture2D button = CropTopLeft(widgets, 0, 66, 200, 20);
            WriteFileIfChanged(Path.Combine(primitiveRoot, "button.png"), button.EncodeToPNG());
            Texture2D buttonPressed = CropTopLeft(widgets, 0, 46, 200, 20);
            WriteFileIfChanged(Path.Combine(primitiveRoot, "button_pressed.png"), buttonPressed.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(toolbelt);
            UnityEngine.Object.DestroyImmediate(button);
            UnityEngine.Object.DestroyImmediate(buttonPressed);
        }

        const int border = 4, size = 12;
        var panel = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int sourceX = x < border ? x : x >= size - border ? 176 - (size - x) : centerSourceX + x - border;
            int sourceY = y < border ? y : y >= size - border ? 166 - (size - y) : centerSourceY + y - border;
            panel.SetPixel(x, size - 1 - y, PixelTopLeft(source, sourceX, sourceY));
        }
        panel.Apply(false, false);
        WriteFileIfChanged(Path.Combine(primitiveRoot, "panel.png"), panel.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(slot);
        if (selection != null) UnityEngine.Object.DestroyImmediate(selection);
        if (widgets != null) UnityEngine.Object.DestroyImmediate(widgets);
        UnityEngine.Object.DestroyImmediate(panel);
        UnityEngine.Object.DestroyImmediate(source);
        return File.Exists(widgetsPath) ? 6 : 2;
    }

    private static Texture2D CropTopLeft(Texture2D source, int x, int y, int width, int height)
    {
        var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
        for (int row = 0; row < height; row++)
        for (int column = 0; column < width; column++)
            result.SetPixel(column, height - 1 - row, PixelTopLeft(source, x + column, y + row));
        result.Apply(false, false);
        return result;
    }

    private static Texture2D BuildToolbeltTexture(Texture2D widgets, int slotCount)
    {
        const int sourceRightBorderX = 181;
        const int height = 22;
        int width = 2 + slotCount * 20;
        var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
        for (int row = 0; row < height; row++)
        for (int column = 0; column < width; column++)
        {
            int sourceX = column == width - 1 ? sourceRightBorderX : column;
            result.SetPixel(column, height - 1 - row, PixelTopLeft(widgets, sourceX, row));
        }
        result.Apply(false, false);
        return result;
    }

    private static void ConfigureGuiPrimitiveImporters()
    {
        foreach (string themeName in new[] { "Default", "UniqueDark" })
        {
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/panel.png",
                new Vector4(4f, 4f, 4f, 4f));
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/slot.png",
                new Vector4(1f, 1f, 1f, 1f));
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/selection.png",
                new Vector4(2f, 2f, 2f, 2f));
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/toolbelt.png",
                Vector4.zero);
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/button.png",
                new Vector4(3f, 3f, 3f, 3f));
            ConfigureGuiSprite(ContentRoot + "/Gui/" + themeName + "/Primitives/button_pressed.png",
                new Vector4(3f, 3f, 3f, 3f));
        }
        ConfigureGuiSprite(ContentRoot + "/Gui/Default/Primitives/furnace_fire.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Default/Primitives/furnace_arrow.png", Vector4.zero);
        foreach (string texture in EmptyEquipmentSlotTextures)
            ConfigureGuiSprite(ContentRoot + "/Gui/Default/Primitives/" + texture + ".png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/heart_empty.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/heart_full.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/heart_half.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/armor_empty.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/armor_half.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/armor_full.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/hunger_empty.png", Vector4.zero);
        ConfigureGuiSprite(ContentRoot + "/Gui/Hud/Primitives/hunger_full.png", Vector4.zero);
    }

    private static int CopyMinecraftData(string sourceRelative, string destinationRelative)
    {
        string source = ToAbsolutePath(MinecraftDataRoot + "/" + sourceRelative);
        if (!File.Exists(source))
        {
            Debug.LogError("Missing vanilla Minecraft GUI resource: " + sourceRelative);
            return 0;
        }
        string destination = ToAbsolutePath(ContentRoot + "/" + destinationRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        CopyFileIfChanged(source, destination);
        return 1;
    }

    private static void ConfigureGuiSprite(string assetPath, Vector4 border)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning("Не удалось настроить GUI sprite: " + assetPath);
            return;
        }

        bool alreadyConfigured = importer.textureType == TextureImporterType.Sprite &&
                                 importer.spriteImportMode == SpriteImportMode.Single &&
                                 Mathf.Approximately(importer.spritePixelsPerUnit, 100f) &&
                                 importer.spriteBorder == border &&
                                 importer.filterMode == FilterMode.Point &&
                                 importer.wrapMode == TextureWrapMode.Clamp &&
                                 !importer.mipmapEnabled &&
                                 importer.textureCompression == TextureImporterCompression.Uncompressed &&
                                 importer.alphaIsTransparency &&
                                 importer.isReadable;
        if (alreadyConfigured) return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.spriteBorder = border;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.isReadable = true;
        importer.SaveAndReimport();
    }

    private static Color PixelTopLeft(Texture2D texture, int x, int y) =>
        texture.GetPixel(x, texture.height - 1 - y);

    private static void MakeColorTransparent(Texture2D texture, Color background)
    {
        Color[] pixels = texture.GetPixels();
        for (int index = 0; index < pixels.Length; index++)
        {
            Color pixel = pixels[index];
            if (Mathf.Approximately(pixel.r, background.r) && Mathf.Approximately(pixel.g, background.g) &&
                Mathf.Approximately(pixel.b, background.b))
                pixels[index] = new Color(pixel.r, pixel.g, pixel.b, 0f);
        }
        texture.SetPixels(pixels);
        texture.Apply(false, false);
    }

    private static void KeepArrowHighlight(Texture2D texture)
    {
        Color[] pixels = texture.GetPixels();
        for (int index = 0; index < pixels.Length; index++)
        {
            Color pixel = pixels[index];
            // The pack stores the arrow's empty, dark backing in the same tile.
            // Only the bright arrow shape is the progress indicator.
            if (pixel.a > 0f && pixel.grayscale < .70f)
                pixels[index] = new Color(pixel.r, pixel.g, pixel.b, 0f);
        }
        texture.SetPixels(pixels);
        texture.Apply(false, false);
    }

    private static int CopyActive(string sourceRelative, string destinationRelative)
        => CopyActiveFromNamespace("minecraft", sourceRelative, destinationRelative);

    private static int CopyActiveFromNamespace(string resourceNamespace, string sourceRelative, string destinationRelative)
    {
        string source = ToAbsolutePath(CacheRoot + "/assets/" + resourceNamespace + "/" + sourceRelative);
        if (!File.Exists(source)) { Debug.LogError("Missing active Minecraft resource: " + sourceRelative); return 0; }
        string destination = ToAbsolutePath(ContentRoot + "/" + destinationRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        if (resourceNamespace.Equals("minecraft", StringComparison.OrdinalIgnoreCase) &&
            destinationRelative.StartsWith("Textures/Block/cactus_", StringComparison.OrdinalIgnoreCase) &&
            (destinationRelative.EndsWith("cactus_side.png", StringComparison.OrdinalIgnoreCase) ||
             destinationRelative.EndsWith("cactus_top.png", StringComparison.OrdinalIgnoreCase) ||
             destinationRelative.EndsWith("cactus_bottom.png", StringComparison.OrdinalIgnoreCase)))
            WriteExpandedCactusTexture(source, destination,
                destinationRelative.EndsWith("cactus_side.png", StringComparison.OrdinalIgnoreCase));
        else
            CopyFileIfChanged(source, destination);
        string metadata = source + ".mcmeta";
        if (File.Exists(metadata)) CopyFileIfChanged(metadata, destination + ".mcmeta");
        else if (File.Exists(destination + ".mcmeta")) File.Delete(destination + ".mcmeta");
        return 1;
    }

    private static void WriteExpandedCactusTexture(string sourcePath, string destinationPath, bool side)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!texture.LoadImage(File.ReadAllBytes(sourcePath)))
                throw new InvalidDataException("Cannot read cactus texture: " + sourcePath);
            int width = texture.width;
            int height = texture.height;
            if (width < 4 || height < 4)
                throw new InvalidDataException("Cactus texture is too small: " + sourcePath);
            Color32[] original = texture.GetPixels32();
            var expanded = new Color32[original.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sourceX = ExpandCactusCoordinate(x, width);
                int sourceY = side ? y : ExpandCactusCoordinate(y, height);
                expanded[y * width + x] = original[sourceY * width + sourceX];
            }
            texture.SetPixels32(expanded);
            texture.Apply(false, false);
            WriteFileIfChanged(destinationPath, texture.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    private static int ExpandCactusCoordinate(int coordinate, int size)
    {
        int inset = Mathf.Max(1, size / 16);
        int halfInterior = (size - inset * 2) / 2;
        // Drop the transparent outer strip and repeat the solid pixels beside the centre.
        if (coordinate < halfInterior) return coordinate + inset;
        if (coordinate < halfInterior + inset * 2) return coordinate;
        return coordinate - inset;
    }

    private static bool CopyFileIfChanged(string source, string destination)
        => WriteFileIfChanged(destination, File.ReadAllBytes(source));

    private static bool WriteFileIfChanged(string path, byte[] content)
    {
        if (File.Exists(path))
        {
            byte[] current = File.ReadAllBytes(path);
            if (current.SequenceEqual(content) ||
                (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && SameImagePixels(current, content)))
                return false;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, content);
        return true;
    }

    private static bool SameImagePixels(byte[] current, byte[] incoming)
    {
        var currentImage = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        var incomingImage = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!currentImage.LoadImage(current) || !incomingImage.LoadImage(incoming) ||
                currentImage.width != incomingImage.width || currentImage.height != incomingImage.height)
                return false;
            Color32[] currentPixels = currentImage.GetPixels32();
            Color32[] incomingPixels = incomingImage.GetPixels32();
            for (int index = 0; index < currentPixels.Length; index++)
            {
                Color32 left = currentPixels[index];
                Color32 right = incomingPixels[index];
                if (left.a != right.a ||
                    (left.a != 0 && (left.r != right.r || left.g != right.g || left.b != right.b)))
                    return false;
            }
            return true;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(currentImage);
            UnityEngine.Object.DestroyImmediate(incomingImage);
        }
    }

    private static void ResetDirectory(string assetPath)
    {
        string absolute = ToAbsolutePath(assetPath);
        string project = ToAbsolutePath(".").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string expectedCache = ToAbsolutePath(CacheRoot);
        if (!absolute.Equals(expectedCache, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to clear unexpected path: " + absolute);
        if (!absolute.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to clear path outside project: " + absolute);
        if (Directory.Exists(absolute)) Directory.Delete(absolute, true);
        Directory.CreateDirectory(absolute);
    }

    private static string FindPackRoot(ZipArchive archive)
    {
        var candidates = archive.Entries
            .Select(entry => NormalizeEntry(entry.FullName))
            .Where(path => path.EndsWith("pack.mcmeta", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path.Count(character => character == '/'))
            .ToArray();
        if (candidates.Length == 0) return ""; // Vanilla client JAR has assets at root.
        return candidates[0].Substring(0, candidates[0].Length - "pack.mcmeta".Length);
    }

    private static ZipArchiveEntry FindEntry(ZipArchive archive, string path) => archive.Entries.FirstOrDefault(
        entry => NormalizeEntry(entry.FullName).Equals(path, StringComparison.OrdinalIgnoreCase));

    private static void ValidatePackFormat(string json)
    {
        var marker = "\"pack_format\"";
        var markerIndex = json.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0) throw new InvalidDataException("pack.mcmeta не содержит pack_format");
        var colon = json.IndexOf(':', markerIndex + marker.Length);
        if (colon < 0) throw new InvalidDataException("Некорректный pack.mcmeta");
        var digits = new string(json.Skip(colon + 1).SkipWhile(character => char.IsWhiteSpace(character))
            .TakeWhile(char.IsDigit).ToArray());
        if (!int.TryParse(digits, out var format)) throw new InvalidDataException("Некорректный pack_format");
        if (format != 6) Debug.LogWarning($"Ожидался pack_format 6 (Minecraft 1.16.2–1.16.5), получен {format}.");
    }

    private static void WriteEntry(ZipArchiveEntry entry, string assetPath)
    {
        if (!IsSafeRelativePath(assetPath)) throw new InvalidDataException("Небезопасный путь назначения: " + assetPath);
        var absolutePath = ToAbsolutePath(assetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(absolutePath) ?? throw new InvalidDataException(assetPath));
        using (var input = entry.Open())
        using (var output = new FileStream(absolutePath, FileMode.Create, FileAccess.Write, FileShare.None))
            input.CopyTo(output);
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using (var input = entry.Open())
        using (var reader = new StreamReader(input)) return reader.ReadToEnd();
    }

    private static string NormalizeEntry(string path) => path.Replace('\\', '/').TrimStart('/');
    private static bool IsSafeRelativePath(string path) => !Path.IsPathRooted(path) &&
        path.Split('/', '\\').All(segment => segment != "..");
    private static string SanitizeSegment(string value) => string.Concat(value.Select(character =>
        char.IsLetterOrDigit(character) || character == '_' || character == '-' || character == '.' ? character : '_'));

    private static string ToAbsolutePath(string path)
    {
        if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
        return Path.GetFullPath(Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath, path));
    }

    private static string ToProjectPath(string absolutePath)
    {
        var projectRoot = (Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath)
            .Replace('\\', '/').TrimEnd('/');
        var normalized = Path.GetFullPath(absolutePath).Replace('\\', '/');
        return normalized.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase)
            ? normalized.Substring(projectRoot.Length + 1)
            : normalized;
    }
}
#endif
