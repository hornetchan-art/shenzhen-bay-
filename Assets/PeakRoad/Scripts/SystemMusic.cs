using UnityEngine;

// iOS system music player (Apple Music queue) control from the pause sheet:
// next track without leaving the game (Plugins/iOS/SystemMusic.mm,
// MPMusicPlayerController.systemMusicPlayer). First tap may ask for
// media-library authorization; the skip then happens in the callback.
public static class SystemMusic {
#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicNext();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicToggle();
#endif

    // resume the current track, or pause it if it is playing
    public static int Toggle() {
#if UNITY_IOS && !UNITY_EDITOR
        try { return PR_SystemMusicToggle(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic: " + e.Message); return -1; }
#else
        return -1;
#endif
    }

    // 1 skipped, 0 authorization requested, -1 denied / not available here
    public static int Next() {
#if UNITY_IOS && !UNITY_EDITOR
        try { return PR_SystemMusicNext(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic: " + e.Message); return -1; }
#else
        return -1;
#endif
    }
}
