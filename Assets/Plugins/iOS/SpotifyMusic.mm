// Spotify control for the pause sheet's single system-music row, via the
// Spotify iOS SDK
// (App Remote, SpotifyiOS.xcframework v5.0.1 from github.com/spotify/ios-sdk;
// use is under the Spotify Developer Terms, and the bundled MPMessagePack
// licence sits beside this file). App Remote talks to the Spotify app on
// the same phone: play/pause and next track without leaving the game,
// after the player authorizes BaySpeed once in the Spotify app.
//
// It needs a Client ID from developer.spotify.com (register an app with
// bundle id com.hornetchan.shenzhenbay and redirect URI
// bayspeed-spotify://spotify-login-callback), filled into
// SystemMusic.SpotifyClientId. With no Client ID every call returns -2
// and nothing happens. The redirect comes back through
// CarImportAppController's openURL (only one app-controller subclass is
// allowed), which forwards our scheme to PR_SpotifyHandleURL below.
// Info.plist gets the URL scheme + LSApplicationQueriesSchemes=spotify
// from IosFileSharing.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <SpotifyiOS/SpotifyiOS.h>

static NSString *const PRSpotifyRedirect = @"bayspeed-spotify://spotify-login-callback";
static NSString *const PRSpotifyTokenKey = @"PRSpotifyAccessToken";

static SPTAppRemote *g_remote;
static NSString *g_clientId;
static int g_pending;          // 0 none, 1 toggle, 2 next: run once connected
static BOOL g_triedAuth;       // one authorize round per tap, no loop

@interface PRSpotifyDelegate : NSObject <SPTAppRemoteDelegate, SPTAppRemotePlayerStateDelegate>
@end

static void PR_RunPending(void) {
    if (!g_remote.isConnected || !g_remote.playerAPI || g_pending == 0) return;
    int action = g_pending; g_pending = 0;
    id<SPTAppRemotePlayerAPI> api = g_remote.playerAPI;
    if (action == 2) {
        [api skipToNext:^(id result, NSError *error) {
            NSLog(@"Spotify next: %@", error ?: @"ok");
            [api resume:nil];   // next means hear the next track, even from pause
        }];
        return;
    }
    [api getPlayerState:^(id result, NSError *error) {
        if (error || ![result conformsToProtocol:@protocol(SPTAppRemotePlayerState)]) {
            NSLog(@"Spotify state: %@", error);
            [api resume:nil];
            return;
        }
        id<SPTAppRemotePlayerState> state = result;
        if (state.isPaused) [api resume:nil]; else [api pause:nil];
    }];
}

static void PR_EnsureRemote(void) {
    if (g_remote || g_clientId.length == 0) return;
    SPTConfiguration *config = [[SPTConfiguration alloc]
        initWithClientID:g_clientId
             redirectURL:[NSURL URLWithString:PRSpotifyRedirect]];
    config.playURI = @"";   // continue the player's last session on authorize
    g_remote = [[SPTAppRemote alloc] initWithConfiguration:config
                                                  logLevel:SPTAppRemoteLogLevelError];
    static PRSpotifyDelegate *delegate;
    if (!delegate) delegate = [PRSpotifyDelegate new];
    g_remote.delegate = delegate;
    NSString *token = [NSUserDefaults.standardUserDefaults stringForKey:PRSpotifyTokenKey];
    if (token.length > 0) g_remote.connectionParameters.accessToken = token;
}

static BOOL PR_SpotifyInstalled(void) {
    return [UIApplication.sharedApplication
        canOpenURL:[NSURL URLWithString:@"spotify://"]];
}

// connect if we hold a token, otherwise send the player to Spotify to
// authorize once (blank URI = their last song keeps/starts playing)
static void PR_ConnectOrAuthorize(void) {
    PR_EnsureRemote();
    if (!g_remote || g_remote.isConnected) { PR_RunPending(); return; }
    if (g_remote.connectionParameters.accessToken.length > 0) {
        [g_remote connect];
        return;
    }
    if (g_triedAuth) return;
    g_triedAuth = YES;
    [g_remote authorizeAndPlayURI:@"" completionHandler:^(BOOL success) {
        NSLog(@"Spotify authorize attempt: %@", success ? @"opened" : @"not installed");
    }];
}

@implementation PRSpotifyDelegate
- (void)appRemoteDidEstablishConnection:(SPTAppRemote *)appRemote {
    NSLog(@"Spotify connected");
    appRemote.playerAPI.delegate = self;
    PR_RunPending();
}
- (void)appRemote:(SPTAppRemote *)appRemote didFailConnectionAttemptWithError:(NSError *)error {
    NSLog(@"Spotify connect failed: %@", error);
    // stale/expired token: drop it and authorize once for this tap
    [NSUserDefaults.standardUserDefaults removeObjectForKey:PRSpotifyTokenKey];
    appRemote.connectionParameters.accessToken = nil;
    if (g_pending != 0 && !g_triedAuth) PR_ConnectOrAuthorize();
}
- (void)appRemote:(SPTAppRemote *)appRemote didDisconnectWithError:(NSError *)error {
    NSLog(@"Spotify disconnected: %@", error);
}
- (void)playerStateDidChange:(id<SPTAppRemotePlayerState>)playerState {
}
@end

// from CarImportAppController openURL; returns 1 if the URL was ours
extern "C" int PR_SpotifyHandleURL(const char *urlUtf8) {
    if (!urlUtf8) return 0;
    NSURL *url = [NSURL URLWithString:[NSString stringWithUTF8String:urlUtf8]];
    if (![url.scheme isEqualToString:@"bayspeed-spotify"]) return 0;
    PR_EnsureRemote();
    if (!g_remote) return 1;
    NSDictionary<NSString *, NSString *> *params =
        [g_remote authorizationParametersFromURL:url];
    NSString *token = params[SPTAppRemoteAccessTokenKey];
    if (token.length > 0) {
        [NSUserDefaults.standardUserDefaults setObject:token forKey:PRSpotifyTokenKey];
        g_remote.connectionParameters.accessToken = token;
        [g_remote connect];   // pending action runs on connect
    } else {
        NSLog(@"Spotify authorization returned no token: %@",
              params[SPTAppRemoteErrorDescriptionKey] ?: params);
        g_pending = 0;
    }
    return 1;
}

extern "C" void PR_SpotifyConfigure(const char *clientIdUtf8) {
    if (!clientIdUtf8) return;
    NSString *clientId = [NSString stringWithUTF8String:clientIdUtf8];
    if ([clientId isEqualToString:g_clientId]) return;
    g_clientId = [clientId copy];
    g_remote = nil;
    PR_EnsureRemote();
}

// returns: 1 done/queued on a live connection, 0 connecting or authorizing
// (the action runs when Spotify hands back), -2 no Client ID configured,
// -3 Spotify app not installed
static int PR_SpotifyAction(int action) {
    if (g_clientId.length == 0) return -2;
    if (!PR_SpotifyInstalled()) return -3;
    g_pending = action;
    g_triedAuth = NO;
    BOOL wasConnected = g_remote.isConnected;
    dispatch_async(dispatch_get_main_queue(), ^{ PR_ConnectOrAuthorize(); });
    return wasConnected ? 1 : 0;
}

// silent pre-connect when we already hold a token (pause sheet opens):
// the tap that follows then switches track inside the game, no jump to
// the Spotify app. Never authorizes - that jump happens once, on a tap,
// only when there is no token yet.
extern "C" void PR_SpotifyConnectIfAuthorized(void) {
    if (g_clientId.length == 0 || !PR_SpotifyInstalled()) return;
    dispatch_async(dispatch_get_main_queue(), ^{
        PR_EnsureRemote();
        if (g_remote && !g_remote.isConnected &&
            g_remote.connectionParameters.accessToken.length > 0)
            [g_remote connect];
    });
}

extern "C" int PR_SpotifyToggle(void) { return PR_SpotifyAction(1); }
extern "C" int PR_SpotifyNext(void) { return PR_SpotifyAction(2); }

// 2 connected, 1 configured, 0 no Client ID, -3 Spotify not installed
extern "C" int PR_SpotifyStatus(void) {
    if (g_clientId.length == 0) return 0;
    if (!PR_SpotifyInstalled()) return -3;
    return g_remote.isConnected ? 2 : 1;
}
