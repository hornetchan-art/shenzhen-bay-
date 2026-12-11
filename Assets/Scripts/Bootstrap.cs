using UnityEngine;
public static class Bootstrap {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init() {
        if (Object.FindAnyObjectByType<CityBuilder>() == null)
            new GameObject("City").AddComponent<CityBuilder>();
    }
}
