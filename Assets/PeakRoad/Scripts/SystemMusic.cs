using UnityEngine;

// Music: the game mixes with whatever music app the player already has
// playing (QQ Music / NetEase / Spotify / Apple Music) and never mutes
// or interrupts it - iOS cannot control another app's playback in
// general, so EnsureMix() sets the audio session to Ambient +
// MixWithOthers (Plugins/iOS/SystemMusic.mm; muteOtherAudioSources is
// also off in ProjectSettings). The pause sheet has ONE system-music
// row controls the Apple Music queue
// (MPMusicPlayerController.systemMusicPlayer). Spotify App Remote was
// tried (fix105-109) and removed from the row: its access token expires
// within the hour, so switching kept jumping to the Spotify app to
// re-authorize, and lan ruled 2026-12-27 "spotify还是跳转 跳转我就不用
// 加里面了" - if it jumps, do not put it in. Spotify still plays mixed
// under the game like every other music app; the SDK code below stays
// dormant (no calls) in case a no-jump route appears.
public static class SystemMusic {
    // Spotify Developer Dashboard client id for bundle
    // com.hornetchan.shenzhenbay, redirect URI
    // bayspeed-spotify://spotify-login-callback (registered
    // 2026-12-27; client id is a public identifier, not a secret).
    public const string SpotifyClientId = "5c19bfaf5a2a4ed7846b60ca86f03258";
    public static bool SpotifyConfigured => SpotifyClientId.Length > 0;

#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicNext();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SystemMusicToggle();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_AudioMixWithOthers();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void PR_SpotifyConfigure(string clientId);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SpotifyToggle();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SpotifyNext();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void PR_SpotifyConnectIfAuthorized();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_SpotifyStatus();   // -3 Spotify not installed
    static bool spotifyConfigured;
    static void ConfigureSpotify() {
        if (spotifyConfigured) return;
        spotifyConfigured = true;
        PR_SpotifyConfigure(SpotifyClientId);
    }
#endif

    // Spotify play/pause: 1 done, 0 connecting/authorizing (runs on
    // return from Spotify), -2 no client id, -3 Spotify not installed
    public static int SpotifyToggle() {
#if UNITY_IOS && !UNITY_EDITOR
        try { ConfigureSpotify(); return PR_SpotifyToggle(); }
        catch (System.Exception e) { Debug.LogWarning("Spotify: " + e.Message); return -1; }
#else
        return SpotifyConfigured ? -1 : -2;
#endif
    }

    // Spotify next track, same return codes as SpotifyToggle
    public static int SpotifyNext() {
#if UNITY_IOS && !UNITY_EDITOR
        try { ConfigureSpotify(); return PR_SpotifyNext(); }
        catch (System.Exception e) { Debug.LogWarning("Spotify: " + e.Message); return -1; }
#else
        return SpotifyConfigured ? -1 : -2;
#endif
    }

    // keep the player's own music playing, mixed under the engine sound
    public static void EnsureMix() {
#if UNITY_IOS && !UNITY_EDITOR
        try { PR_AudioMixWithOthers(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic mix: " + e.Message); }
#endif
    }

    // resume the current Apple Music track, or pause it if playing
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
