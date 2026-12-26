using UnityEngine;

// Music: the game mixes with whatever music app the player already has
// playing (QQ Music / NetEase / Spotify / Apple Music) and never mutes
// or interrupts it - iOS cannot control another app's playback, so
// EnsureMix() sets the audio session to Ambient + MixWithOthers
// (Plugins/iOS/SystemMusic.mm; muteOtherAudioSources is also off in
// ProjectSettings). The pause-sheet play/pause + next buttons control
// the Apple Music queue only (MPMusicPlayerController.systemMusicPlayer);
// first tap may ask for media-library authorization.
public static class SystemMusic {
#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicNext();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicToggle();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_AudioMixWithOthers();
#endif

    // keep the player's own music playing, mixed under the engine sound
    public static void EnsureMix() {
#if UNITY_IOS && !UNITY_EDITOR
        try { PR_AudioMixWithOthers(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic mix: " + e.Message); }
#endif
    }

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
