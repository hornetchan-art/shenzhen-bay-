using UnityEngine;
using UnityEngine.SceneManagement;

public static class Bootstrap {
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
