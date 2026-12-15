using UnityEngine;
using UnityEngine.SceneManagement;

public static class Bootstrap {
    // Automated runs render to a virtual display that reports 0 Hz; waiting for vsync there
    // never returns, so turn it off before the first frame.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Early() {
        var args = System.Environment.GetCommandLineArgs();
        if (System.Array.IndexOf(args, "-autoshot") >= 0) {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            // Xvfb has no window manager, so the window never gets focus; without this the
            // player pauses after its first frame (the "stalled first frame")
            Application.runInBackground = true;
            AutoShot.NoGui = System.Array.IndexOf(args, "-autoshot-gui") < 0;
            // iOS Simulator screenshots (autoshot.yml mode sim): the simulated phone stays upright, the game turns
            if (Application.platform == RuntimePlatform.IPhonePlayer) Screen.orientation = ScreenOrientation.LandscapeLeft;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init() {
        EnsureMenu();
        // GameMenu.BackToMenu reloads the scene; put the menu back each time
        SceneManager.sceneLoaded += (scene, mode) => EnsureMenu();
    }

    static void EnsureMenu() {
        if (Object.FindAnyObjectByType<GameMenu>() == null && Object.FindAnyObjectByType<CityBuilder>() == null
            && Object.FindAnyObjectByType<PeakRoadGame>() == null)
            new GameObject("Menu").AddComponent<GameMenu>();
    }
}
