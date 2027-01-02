// Spotify control for the pause sheet's single system-music row, via the
// Spotify iOS SDK (App Remote + SPTSessionManager, SpotifyiOS.xcframework
// v5.0.1 from github.com/spotify/ios-sdk; use is under the Spotify
// Developer Terms, and the bundled MPMessagePack licence sits beside
// this file). App Remote talks to the Spotify app on the same phone:
// play/pause and next track without leaving the game.
//
// Authorization (lan 2026-12-27: switch inside the program, and after
// authorizing once it must not jump again next time): the first version
// used authorizeAndPlayURI, which hands back only a bare access token -
// no refresh token, dead within the hour - and deleted that token on any
// connection failure, so switching kept jumping to Spotify to
// re-authorize. Now SPTSessionManager runs the PKCE flow (no token-swap
// URLs in the configuration, no backend, no client secret): one
// authorization jump the first time, the whole SPTSession (access +
// refresh token) is archived to NSUserDefaults, and every later launch
// restores it and renews silently with the refresh token when the access
// token expires. Connection failures never delete the session. The only
// remaining jump is waking a Spotify app that is not running at all
// (SDK rule: connect cannot wake it, authorizeAndPlayURI can) - when
// music is playing, Spotify is running and switches stay in-game.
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
static NSString *const PRSpotifySessionKey = @"PRSpotifySession";
static NSString *const PRSpotifyLegacyTokenKey = @"PRSpotifyAccessToken";

static SPTAppRemote *g_remote;
static SPTSessionManager *g_sessionManager;
static NSString *g_clientId;
static NSString *const PRSpotifyUrlTokenKey = @"PRSpotifyUrlToken";   // token from authorizeAndPlayURI
static int g_pending;          // 0 none, 1 toggle, 2 next: run once connected
static BOOL g_triedAuth;       // one authorize/wake jump per tap, no loop
static BOOL g_renewing;        // a silent refresh is already in flight

@interface PRSpotifyDelegate : NSObject <SPTAppRemoteDelegate,
                                         SPTAppRemotePlayerStateDelegate,
                                         SPTSessionManagerDelegate>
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

static void PR_SaveSession(SPTSession *session) {
    if (!session) return;
    NSError *error = nil;
    NSData *data = [NSKeyedArchiver archivedDataWithRootObject:session
                                          requiringSecureCoding:YES
                                                          error:&error];
    if (data) {
        [NSUserDefaults.standardUserDefaults setObject:data forKey:PRSpotifySessionKey];
        [NSUserDefaults.standardUserDefaults synchronize];   // night20: survive a kill right after authorizing
    } else {
        NSLog(@"Spotify session archive failed: %@", error);
    }
}

static SPTSession *PR_RestoreSession(void) {
    NSData *data = [NSUserDefaults.standardUserDefaults dataForKey:PRSpotifySessionKey];
    if (!data) return nil;
    NSError *error = nil;
    SPTSession *session = nil;
    @try {   // night21: a corrupt/foreign archive must not crash game entry
        session = [NSKeyedUnarchiver unarchivedObjectOfClass:SPTSession.class
                                                    fromData:data
                                                       error:&error];
    } @catch (NSException *e) {
        NSLog(@"Spotify session restore exception: %@", e);
        [NSUserDefaults.standardUserDefaults removeObjectForKey:PRSpotifySessionKey];
        return nil;
    }
    if (!session) NSLog(@"Spotify session restore failed: %@", error);
    return session;
}

static void PR_EnsureRemote(void) {
    if (g_remote || g_clientId.length == 0) return;
    SPTConfiguration *config = [[SPTConfiguration alloc]
        initWithClientID:g_clientId
             redirectURL:[NSURL URLWithString:PRSpotifyRedirect]];
    config.playURI = @"";   // continue the player's last session on authorize
    // no tokenSwapURL/tokenRefreshURL: PKCE, refresh needs no backend
    g_remote = [[SPTAppRemote alloc] initWithConfiguration:config
                                                  logLevel:SPTAppRemoteLogLevelError];
    static PRSpotifyDelegate *delegate;
    if (!delegate) delegate = [PRSpotifyDelegate new];
    g_remote.delegate = delegate;
    g_sessionManager = [[SPTSessionManager alloc] initWithConfiguration:config
                                                               delegate:delegate];
    // the pre-PKCE build stored a bare access token with no refresh
    // token; it cannot be renewed, so drop it (one fresh authorize)
    [NSUserDefaults.standardUserDefaults removeObjectForKey:PRSpotifyLegacyTokenKey];
    SPTSession *session = PR_RestoreSession();
    if (session) {
        g_sessionManager.session = session;
        g_remote.connectionParameters.accessToken = session.accessToken;
    }
}

static BOOL PR_SpotifyInstalled(void) {
    return [UIApplication.sharedApplication
        canOpenURL:[NSURL URLWithString:@"spotify://"]];
}

// session usable for connect right now (60s leeway before expiry)
static BOOL PR_SessionFresh(void) {
    SPTSession *session = g_sessionManager.session;
    if (!session || session.accessToken.length == 0) return NO;
    return [session.expirationDate timeIntervalSinceNow] > 60;
}

static void PR_AuthorizeOnce(void);   // fwd

// connect with the stored session, renew it silently first if expired,
// authorize (one jump) only when there is no usable session at all
static void PR_ConnectOrAuthorize(void) {
    PR_EnsureRemote();
    if (!g_remote) return;
    if (g_remote.isConnected) { PR_RunPending(); return; }
    if (PR_SessionFresh()) {
        g_remote.connectionParameters.accessToken =
            g_sessionManager.session.accessToken;
        [g_remote connect];
        return;
    }
    SPTSession *session = g_sessionManager.session;
    if (session.refreshToken.length > 0) {
        if (!g_renewing) {
            g_renewing = YES;
            [g_sessionManager renewSession];   // silent, no app jump
        }
        return;
    }
    // night20 re-authorize loop: a bare authorizeAndPlayURI token (1 h, no refresh)
    // used to pre-empt the PKCE authorize here, fail, wake-jump, save another bare
    // token and repeat every launch - the renewable session was never created.
    // No refresh session -> PKCE authorize once; the bare token is dropped.
    [NSUserDefaults.standardUserDefaults removeObjectForKey:PRSpotifyUrlTokenKey];
    PR_AuthorizeOnce();
}

static void PR_AuthorizeOnce(void) {
    if (g_triedAuth) { g_pending = 0; return; }
    g_triedAuth = YES;
    [g_sessionManager initiateSessionWithScope:SPTAppRemoteControlScope
                                       options:SPTDefaultAuthorizationOption
                                      campaign:nil];
}

@implementation PRSpotifyDelegate
- (void)appRemoteDidEstablishConnection:(SPTAppRemote *)appRemote {
    NSLog(@"Spotify connected");
    appRemote.playerAPI.delegate = self;
    PR_RunPending();
}
- (void)appRemote:(SPTAppRemote *)appRemote didFailConnectionAttemptWithError:(NSError *)error {
    NSLog(@"Spotify connect failed: %@", error);
    // never delete the session here: a failed connect usually just means
    // the Spotify app is not running, and the stored refresh token is
    // what keeps later switches jump-free. Expired access token ->
    // silent renew; fresh token but app not running -> one wake jump
    // for this tap (authorizeAndPlayURI is the SDK's only wake route;
    // its returned token is used for this connection only, the archived
    // PKCE session stays the renewable one).
    if (g_pending == 0) return;
    if (!PR_SessionFresh() &&
        g_sessionManager.session.refreshToken.length > 0) {
        PR_ConnectOrAuthorize();
        return;
    }
    if (g_sessionManager.session.refreshToken.length == 0) { PR_AuthorizeOnce(); return; }
    if (g_triedAuth) { g_pending = 0; return; }
    g_triedAuth = YES;
    [g_remote authorizeAndPlayURI:@"" completionHandler:^(BOOL success) {
        NSLog(@"Spotify wake attempt: %@", success ? @"opened" : @"not installed");
        if (!success) g_pending = 0;
    }];
}
- (void)appRemote:(SPTAppRemote *)appRemote didDisconnectWithError:(NSError *)error {
    NSLog(@"Spotify disconnected: %@", error);
}
- (void)playerStateDidChange:(id<SPTAppRemotePlayerState>)playerState {
}
- (void)sessionManager:(SPTSessionManager *)manager
    didInitiateSession:(SPTSession *)session {
    NSLog(@"Spotify session initiated");
    PR_SaveSession(session);
    g_remote.connectionParameters.accessToken = session.accessToken;
    if (!g_remote.isConnected) [g_remote connect];
}
- (void)sessionManager:(SPTSessionManager *)manager
       didRenewSession:(SPTSession *)session {
    NSLog(@"Spotify session renewed silently");
    g_renewing = NO;
    PR_SaveSession(session);
    g_remote.connectionParameters.accessToken = session.accessToken;
    if (!g_remote.isConnected) [g_remote connect];   // night20: pre-connect renewals connect too
}
- (void)sessionManager:(SPTSessionManager *)manager
      didFailWithError:(NSError *)error {
    NSLog(@"Spotify session failed: %@", error);
    BOOL wasRenewing = g_renewing;
    g_renewing = NO;
    if (g_pending == 0) return;
    // refresh token dead/revoked: one fresh authorize for this tap;
    // authorize itself failed (denied etc.): give up quietly
    if (wasRenewing) {
        [NSUserDefaults.standardUserDefaults removeObjectForKey:PRSpotifySessionKey];
        manager.session = nil;
        PR_AuthorizeOnce();
    } else {
        g_pending = 0;
    }
}
@end

// from CarImportAppController openURL; returns 1 if the URL was ours
extern "C" int PR_SpotifyHandleURL(const char *urlUtf8) {
    if (!urlUtf8) return 0;
    NSURL *url = [NSURL URLWithString:[NSString stringWithUTF8String:urlUtf8]];
    if (![url.scheme isEqualToString:@"bayspeed-spotify"]) return 0;
    PR_EnsureRemote();
    if (!g_remote) return 1;
    // PKCE authorize callback first (code exchange happens in the SDK,
    // didInitiateSession then saves + connects)
    if ([g_sessionManager application:UIApplication.sharedApplication
                              openURL:url
                              options:@{}]) return 1;
    // wake-flow callback: bare access token for this connection only
    NSDictionary<NSString *, NSString *> *params =
        [g_remote authorizationParametersFromURL:url];
    NSString *token = params[SPTAppRemoteAccessTokenKey];
    if (token.length > 0) {
        g_remote.connectionParameters.accessToken = token;
        [NSUserDefaults.standardUserDefaults setObject:token forKey:PRSpotifyUrlTokenKey];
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
    g_sessionManager = nil;
    PR_EnsureRemote();
}

// returns: 1 done/queued on a live connection, 0 connecting, renewing or
// authorizing (the action runs when Spotify hands back), -2 no Client ID
// configured, -3 Spotify app not installed
static int PR_SpotifyAction(int action) {
    if (g_clientId.length == 0) return -2;
    if (!PR_SpotifyInstalled()) return -3;
    g_pending = action;
    g_triedAuth = NO;
    BOOL wasConnected = g_remote.isConnected;
    dispatch_async(dispatch_get_main_queue(), ^{ PR_ConnectOrAuthorize(); });
    return wasConnected ? 1 : 0;
}

// silent pre-connect when the pause sheet opens: restore/renew the
// session and connect in the background, so the tap that follows
// switches track inside the game with no jump. Never authorizes - that
// one jump happens on a tap, only when no session was ever stored.
extern "C" void PR_SpotifyConnectIfAuthorized(void) {
    if (g_clientId.length == 0 || !PR_SpotifyInstalled()) return;
    dispatch_async(dispatch_get_main_queue(), ^{
        PR_EnsureRemote();
        if (!g_remote || g_remote.isConnected) return;
        if (PR_SessionFresh()) {
            g_remote.connectionParameters.accessToken =
                g_sessionManager.session.accessToken;
            [g_remote connect];
        } else if (g_sessionManager.session.refreshToken.length > 0 &&
                   !g_renewing) {
            g_renewing = YES;
            [g_sessionManager renewSession];
        }
    });
}

extern "C" int PR_SpotifyToggle(void) { return PR_SpotifyAction(1); }
extern "C" int PR_SpotifyNext(void) { return PR_SpotifyAction(2); }

// 2 connected, 3 authorized (stored session, tap connects silently - no
// re-authorize), 1 configured only, 0 no Client ID, -3 not installed
extern "C" int PR_SpotifyStatus(void) {
    if (g_clientId.length == 0) return 0;
    if (!PR_SpotifyInstalled()) return -3;
    if (g_remote.isConnected) return 2;
    // night21: status is polled every pause-sheet frame - no side effects here
    // (PR_EnsureRemote creates the SDK objects + restores the session). Configure
    // already ensured it; before that, a stored session blob means authorized.
    if (g_sessionManager) return g_sessionManager.session.refreshToken.length > 0 ? 3 : 1;
    return [NSUserDefaults.standardUserDefaults dataForKey:PRSpotifySessionKey].length > 0 ? 3 : 1;
}
