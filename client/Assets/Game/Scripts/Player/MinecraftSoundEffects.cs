using System;
using System.Collections.Generic;
using UnityEngine;

// The sound names are the paths from the Minecraft 1.16 asset index.
// Resources.LoadAll is cached so a footstep never scans the asset database.
public static class MinecraftSoundEffects
{
    private const string Root = "Sounds/Minecraft116/";
    private static readonly Dictionary<string, AudioClip[]> Groups = new Dictionary<string, AudioClip[]>();
    private static readonly Dictionary<string, int> LastVariants = new Dictionary<string, int>();
    private static AudioSource uiSource;

    public static void PlayBreak(AudioSource source, Items block) =>
        PlayGroup(source, "dig/" + Material(block), 0.8f);

    public static void PlayBlockHit(AudioSource source, Items block) =>
        PlayGroup(source, "step/" + Material(block), 0.16f);

    public static void PlayPlace(AudioSource source, Items block) =>
        PlayGroup(source, "dig/" + Material(block), 0.55f);

    public static void PlayStep(AudioSource source, Items ground, float volume = 0.25f) =>
        PlayGroup(source, "step/" + Material(ground), volume);

    public static void PlaySwing(AudioSource source) => PlayGroup(source, "entity/player/attack/weak", 0.55f);
    public static void PlayHit(AudioSource source) => PlayGroup(source, "entity/player/attack/strong", 0.8f);
    public static void PlayPain(AudioSource source) => PlayGroup(source, "damage/hit", 0.75f);
    public static void PlayDeath(AudioSource source) => PlayClip(source, "damage/fallbig", 0.9f);
    public static void PlayPickup(AudioSource source) => PlayClip(source, "random/pop", 0.55f);
    public static void PlayRemotePickup(Vector3 position)
    {
        AudioClip clip = GameContent.Load<AudioClip>(Root + "random/pop");
        if (clip != null) AudioSource.PlayClipAtPoint(clip, position, 0.3f);
    }
    public static void PlayJump(AudioSource source, Items ground) => PlayStep(source, ground, 0.35f);
    public static void PlayChest(AudioSource source) => PlayClip(source, "block/chest/open", 0.7f);
    public static void PlayDoor(AudioSource source, bool opening) =>
        PlayClip(source, opening ? "block/wooden_door/open" : "block/wooden_door/close", 0.7f);

    public static void PlayUiClick()
    {
        if (uiSource == null)
        {
            var objectForSound = new GameObject("UI Sound Effects");
            UnityEngine.Object.DontDestroyOnLoad(objectForSound);
            uiSource = objectForSound.AddComponent<AudioSource>();
            uiSource.playOnAwake = false;
            uiSource.spatialBlend = 0f;
        }
        PlayClip(uiSource, "random/click", 0.3f);
    }

    private static void PlayGroup(AudioSource source, string path, float volume)
    {
        if (source == null) return;
        if (!Groups.TryGetValue(path, out AudioClip[] clips))
        {
            int separator = path.LastIndexOf('/');
            string directory = path.Substring(0, separator);
            string prefix = path.Substring(separator + 1);
            AudioClip[] candidates = GameContent.LoadAll<AudioClip>(Root + directory);
            var matching = new List<AudioClip>(candidates.Length);
            foreach (AudioClip candidate in candidates)
                if (candidate.name.StartsWith(prefix, StringComparison.Ordinal)) matching.Add(candidate);
            clips = matching.ToArray();
            Groups[path] = clips;
        }
        if (clips.Length == 0) return;
        int previous = LastVariants.TryGetValue(path, out int last) ? last : -1;
        int selected = previous < 0 || clips.Length == 1
            ? UnityEngine.Random.Range(0, clips.Length)
            : UnityEngine.Random.Range(0, clips.Length - 1);
        if (previous >= 0 && clips.Length > 1 && selected >= previous) selected++;
        LastVariants[path] = selected;
        source.PlayOneShot(clips[selected], volume);
    }

    private static void PlayClip(AudioSource source, string path, float volume)
    {
        if (source == null) return;
        AudioClip clip = GameContent.Load<AudioClip>(Root + path);
        if (clip != null) source.PlayOneShot(clip, volume);
    }

    private static string Material(Items block)
    {
        if (!BlockRegistry.Types.TryGetValue(block, out BlockType type)) return "stone";
        string name = type.Name ?? string.Empty;
        if (name.IndexOf("Gravel", StringComparison.OrdinalIgnoreCase) >= 0) return "gravel";
        if (name.IndexOf("Sand", StringComparison.OrdinalIgnoreCase) >= 0) return "sand";
        if (name.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Dirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Leaves", StringComparison.OrdinalIgnoreCase) >= 0 ||
            type.Category == BlockCategory.Plant || type.Category == BlockCategory.Grass) return "grass";
        if (type.RequiredTool == ToolCategory.Axe || type.EffecientTool == ToolCategory.Axe ||
            type.Category == BlockCategory.Door || name.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Log", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Plank", StringComparison.OrdinalIgnoreCase) >= 0) return "wood";
        return "stone";
    }
}
