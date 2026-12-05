using UnityEditor;
using MyFPS.Combat;

/// <summary>
/// Tools > Web Build > Simulate Web Build: in Play mode, behave like the WebGL build does —
/// VFX Graph effects swapped for particle fallbacks, and the "Click to play" pause screen.
/// Takes effect on the next Play.
/// </summary>
public static class WebBuildMenu
{
    private const string MenuPath = "Tools/Web Build/Simulate Web Build";

    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        EditorPrefs.SetBool(VfxFallback.SimulateWebKey, !EditorPrefs.GetBool(VfxFallback.SimulateWebKey, false));
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, EditorPrefs.GetBool(VfxFallback.SimulateWebKey, false));
        return true;
    }
}
