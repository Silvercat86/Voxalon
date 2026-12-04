using UnityEditor;
using UnityEngine;

public static class VoxalonEditorPlayMode
{
    private const string PublicBuildMenu = "Tools/Voxalon/Play Mode/Profile/Public Build";
    private const string PublicLocalMenu = "Tools/Voxalon/Play Mode/Profile/Public UI + Local Docker";
    private const string DevelopmentMenu = "Tools/Voxalon/Play Mode/Profile/Development Menu";
    private const string ReplayFirstLaunchMenu = "Tools/Voxalon/Play Mode/Replay First Launch Once";
    private const string AutoControlsMenu = "Tools/Voxalon/Play Mode/Controls/Auto Detect";
    private const string MobileControlsMenu = "Tools/Voxalon/Play Mode/Controls/Forced Mobile";
    private const string DesktopControlsMenu = "Tools/Voxalon/Play Mode/Controls/Forced Desktop";

    [MenuItem(PublicBuildMenu, false, 100)]
    private static void SelectPublicBuild() => Select(ClientEntryProfile.PublicBuild);

    [MenuItem(PublicLocalMenu, false, 101)]
    private static void SelectPublicLocal() => Select(ClientEntryProfile.PublicUiLocalServer);

    [MenuItem(DevelopmentMenu, false, 102)]
    private static void SelectDevelopment() => Select(ClientEntryProfile.Development);

    [MenuItem(ReplayFirstLaunchMenu, false, 120)]
    private static void ReplayFirstLaunch()
    {
        EditorPrefs.SetBool(GameBootstrap.ReplayFirstLaunchEditorKey, true);
        Debug.Log("VOXALON: first-launch auto entry will run once on the next Play Mode start.");
    }

    [MenuItem(PublicBuildMenu, true)]
    private static bool CheckPublicBuild() => Check(PublicBuildMenu, ClientEntryProfile.PublicBuild);

    [MenuItem(PublicLocalMenu, true)]
    private static bool CheckPublicLocal() => Check(PublicLocalMenu, ClientEntryProfile.PublicUiLocalServer);

    [MenuItem(DevelopmentMenu, true)]
    private static bool CheckDevelopment() => Check(DevelopmentMenu, ClientEntryProfile.Development);

    [MenuItem(AutoControlsMenu, false, 200)]
    private static void SelectAutoControls() => SelectControls(EditorControlProfile.Automatic);

    [MenuItem(MobileControlsMenu, false, 201)]
    private static void SelectMobileControls() => SelectControls(EditorControlProfile.ForcedMobile);

    [MenuItem(DesktopControlsMenu, false, 202)]
    private static void SelectDesktopControls() => SelectControls(EditorControlProfile.ForcedDesktop);

    [MenuItem(AutoControlsMenu, true)]
    private static bool CheckAutoControls() => CheckControls(AutoControlsMenu, EditorControlProfile.Automatic);

    [MenuItem(MobileControlsMenu, true)]
    private static bool CheckMobileControls() => CheckControls(MobileControlsMenu, EditorControlProfile.ForcedMobile);

    [MenuItem(DesktopControlsMenu, true)]
    private static bool CheckDesktopControls() => CheckControls(DesktopControlsMenu, EditorControlProfile.ForcedDesktop);

    private static void Select(ClientEntryProfile profile)
    {
        EditorPrefs.SetInt(ClientEntryProfileSettings.EditorPreferenceKey, (int)profile);
        Debug.Log($"VOXALON Editor Play profile selected: {profile}. Restart Play Mode to apply.");
    }

    private static bool Check(string menu, ClientEntryProfile profile)
    {
        Menu.SetChecked(menu, ClientEntryProfileSettings.Current == profile);
        return true;
    }

    private static void SelectControls(EditorControlProfile profile)
    {
        EditorPrefs.SetInt(EditorControlProfileSettings.EditorPreferenceKey, (int)profile);
        MinecraftButtonFactory.SetTouchMode(TouchControlMode.ApplyEditorProfile(
            profile, MobileGameplayControls.DetectInitialTouchMode()));
        Debug.Log($"VOXALON Editor controls selected: {profile}.");
    }

    private static bool CheckControls(string menu, EditorControlProfile profile)
    {
        Menu.SetChecked(menu, EditorControlProfileSettings.Current == profile);
        return true;
    }
}
