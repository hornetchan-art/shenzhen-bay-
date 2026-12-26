// iOS system music player (Apple Music / Music app queue) next-track control
// for the pause sheet: skip to the next item and keep playing, without
// leaving the game. Controlling the system player needs media-library
// authorization (NSAppleMusicUsageDescription in Info.plist, added by
// IosFileSharing); the first tap asks, later taps skip straight away.
#import <Foundation/Foundation.h>
#import <MediaPlayer/MediaPlayer.h>

static void PR_TogglePlayPause(void) {
    MPMusicPlayerController *player = [MPMusicPlayerController systemMusicPlayer];
    if (player.playbackState == MPMusicPlaybackStatePlaying) [player pause];
    else [player play];
}

static void PR_SkipNext(void) {
    MPMusicPlayerController *player = [MPMusicPlayerController systemMusicPlayer];
    [player skipToNextItem];
    [player play];
}

// returns: 1 skipped, 0 authorization requested (tap again once granted), -1 denied/restricted
extern "C" int PR_SystemMusicNext(void) {
    MPMediaLibraryAuthorizationStatus status = [MPMediaLibrary authorizationStatus];
    if (status == MPMediaLibraryAuthorizationStatusAuthorized) {
        dispatch_async(dispatch_get_main_queue(), ^{ PR_SkipNext(); });
        return 1;
    }
    if (status == MPMediaLibraryAuthorizationStatusNotDetermined) {
        [MPMediaLibrary requestAuthorization:^(MPMediaLibraryAuthorizationStatus granted) {
            if (granted == MPMediaLibraryAuthorizationStatusAuthorized)
                dispatch_async(dispatch_get_main_queue(), ^{ PR_SkipNext(); });
        }];
        return 0;
    }
    return -1;
}

// returns: 1 toggled, 0 authorization requested, -1 denied/restricted
extern "C" int PR_SystemMusicToggle(void) {
    MPMediaLibraryAuthorizationStatus status = [MPMediaLibrary authorizationStatus];
    if (status == MPMediaLibraryAuthorizationStatusAuthorized) {
        dispatch_async(dispatch_get_main_queue(), ^{ PR_TogglePlayPause(); });
        return 1;
    }
    if (status == MPMediaLibraryAuthorizationStatusNotDetermined) {
        [MPMediaLibrary requestAuthorization:^(MPMediaLibraryAuthorizationStatus granted) {
            if (granted == MPMediaLibraryAuthorizationStatusAuthorized)
                dispatch_async(dispatch_get_main_queue(), ^{ PR_TogglePlayPause(); });
        }];
        return 0;
    }
    return -1;
}
