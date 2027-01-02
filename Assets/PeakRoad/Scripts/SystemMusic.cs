using UnityEngine;

// Music: the game mixes with whatever music app the player already has
// playing (QQ Music / NetEase / Spotify / Apple Music) and never mutes
// or interrupts it - iOS cannot control another app's playback in
// general, so EnsureMix() sets the audio session to Ambient +
// MixWithOthers (Plugins/iOS/SystemMusic.mm; muteOtherAudioSources is
// also off in ProjectSettings). The pause sheet has ONE system-music
// row (lan 2026-12-27: Spotify must switch inside the game, same row as
// system music - no separate Spotify row, no jumping to the app, and
// after authorizing once it must not jump again next time): with
// Spotify installed the row controls Spotify via its App Remote SDK.
// Authorization is SPTSessionManager PKCE (SpotifyMusic.mm): one jump
// the first time, the session incl. refresh token is stored, later
// launches restore it and renew silently, and the pause sheet
// pre-connects - every switch after the first stays in-game. (fix110
// removed Spotify from the row because the old authorizeAndPlayURI
// flow held only a bare 1-hour access token and deleted it on any
// connection failure, so it kept re-authorizing; lan then ruled it
// back in, in-program.) Without Spotify the row controls the Apple
// Music queue (MPMusicPlayerController.systemMusicPlayer).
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

    // keep the player's own music playing, mixed under the engine sound;
    // also silently pre-connect Spotify if authorized before, so the
    // pause-sheet row switches track in-game with no app jump
    // preconnect=false at game entry (CarAudio.Start, still loading): night21 -
    // no Spotify SDK connect/renew while the world loads (memory peak + a possible
    // app jump before the game is even in). The pause sheet opening pre-connects.
    public static void EnsureMix(bool preconnect = true) {
#if UNITY_IOS && !UNITY_EDITOR
        try {
            PR_AudioMixWithOthers();
            if (preconnect) { ConfigureSpotify(); PR_SpotifyConnectIfAuthorized(); }
        }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic mix: " + e.Message); }
#endif
    }

    // the unified row routes to Spotify when it is installed (first tap
    // authorizes once in the Spotify app, every switch after that is
    // in-game); Apple Music queue only when Spotify is absent
    static bool UseSpotify {
        get {
#if UNITY_IOS && !UNITY_EDITOR
            try { ConfigureSpotify(); return PR_SpotifyStatus() != -3; }
            catch { return false; }
#else
            return false;
#endif
        }
    }

    // resume the current track, or pause it if it is playing
    // (Spotify in-game when installed, Apple Music queue otherwise)
    // Spotify installed but not connected (any action now would switch apps)
    public static bool NeedsConnect {
        get {
#if UNITY_IOS && !UNITY_EDITOR
            try { ConfigureSpotify(); return PR_SpotifyStatus() == 1; }
            catch { return false; }
#else
            return false;
#endif
        }
    }

    public static int Toggle() {
        if (UseSpotify) return SpotifyToggle();
#if UNITY_IOS && !UNITY_EDITOR
        try { return PR_SystemMusicToggle(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic: " + e.Message); return -1; }
#else
        return -1;
#endif
    }

    // 1 skipped, 0 authorization requested, -1 denied / not available here
    // (Spotify in-game when installed, Apple Music queue otherwise)
    public static int Next() {
        if (UseSpotify) return SpotifyNext();
#if UNITY_IOS && !UNITY_EDITOR
        try { return PR_SystemMusicNext(); }
        catch (System.Exception e) { Debug.LogWarning("SystemMusic: " + e.Message); return -1; }
#else
        return -1;
#endif
    }
}
