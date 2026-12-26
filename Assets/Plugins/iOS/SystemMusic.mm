// iOS music: (1) mix, never mute - the player's own music app (QQ Music,
// NetEase, Spotify, Apple Music...) keeps playing alongside the engine
// sound. iOS has no public API to control another app's playback, so the
// game must not interrupt it: AVAudioSession Ambient + MixWithOthers,
// re-applied on becoming active (Unity may reset the session), plus
// muteOtherAudioSources=0 in ProjectSettings. (2) pause-sheet play/pause
// + next track for the Apple Music / Music app queue only
// (MPMusicPlayerController.systemMusicPlayer); controlling it needs
// media-library authorization (NSAppleMusicUsageDescription in
// Info.plist, added by IosFileSharing), first tap asks, later taps act.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#import <MediaPlayer/MediaPlayer.h>

static void PR_ApplyAudioMix(void) {
    AVAudioSession *session = [AVAudioSession sharedInstance];
    NSError *err = nil;
    [session setCategory:AVAudioSessionCategoryAmbient
             withOptions:AVAudioSessionCategoryOptionMixWithOthers
                   error:&err];
    [session setActive:YES error:&err];
}

// returns 1 (applied; mixing is always safe to request)
extern "C" int PR_AudioMixWithOthers(void) {
    dispatch_async(dispatch_get_main_queue(), ^{ PR_ApplyAudioMix(); });
    return 1;
}

__attribute__((constructor)) static void PR_AudioMixInit(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        PR_ApplyAudioMix();
        [[NSNotificationCenter defaultCenter]
            addObserverForName:UIApplicationDidBecomeActiveNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(NSNotification *note) { PR_ApplyAudioMix(); }];
    });
}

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
