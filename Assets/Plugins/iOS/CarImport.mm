// Car import: document picker (Files/iCloud) and "Open in BaySpeed" share-sheet
// handling. Picked/opened files are copied into Documents (the app's
// persistentDataPath) and reported to the CarImportPicker GameObject.
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#import "UnityAppController.h"
#include <string.h>
#import <objc/runtime.h>

extern "C" void UnitySendMessage(const char *obj, const char *method, const char *msg);
// SpotifyMusic.mm: authorization redirect (bayspeed-spotify://...)
extern "C" int PR_SpotifyHandleURL(const char *urlUtf8);

static NSString *DocumentsDir(void) {
    return NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES).firstObject;
}

// copy into Documents, keep the name, de-duplicate with " 2", " 3", ...
static NSString *CopyToDocuments(NSURL *src) {
    BOOL scoped = [src startAccessingSecurityScopedResource];
    NSString *name = src.lastPathComponent;
    NSString *base = [name stringByDeletingPathExtension];
    NSString *ext = name.pathExtension;
    NSString *dst = [DocumentsDir() stringByAppendingPathComponent:name];
    NSFileManager *fm = NSFileManager.defaultManager;
    for (int i = 2; [fm fileExistsAtPath:dst]; i++)
        dst = [DocumentsDir() stringByAppendingPathComponent:
               [NSString stringWithFormat:@"%@ %d.%@", base, i, ext]];
    NSError *err = nil;
    BOOL ok = [fm copyItemAtURL:src toURL:[NSURL fileURLWithPath:dst] error:&err];
    if (scoped) [src stopAccessingSecurityScopedResource];
    if (!ok) { NSLog(@"CarImport copy failed: %@", err); return nil; }
    return dst;
}

static void ReportPicked(NSString *path) {
    if (!path) return;
    // also stash it: an open-in can arrive before Unity/C# is listening
    [NSUserDefaults.standardUserDefaults setObject:path forKey:@"PRPendingImport"];
    UnitySendMessage("CarImportPicker", "OnPicked", path.UTF8String);
}

@interface CarImportPickerDelegate : NSObject <UIDocumentPickerDelegate>
@end
@implementation CarImportPickerDelegate
- (void)documentPicker:(UIDocumentPickerViewController *)controller
        didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls {
    if (urls.count > 0) ReportPicked(CopyToDocuments(urls.firstObject));
}
@end

static CarImportPickerDelegate *g_delegate;

extern "C" void PR_PickCarFile(void) {
    if (!g_delegate) g_delegate = [CarImportPickerDelegate new];
    NSMutableArray<UTType *> *types = [NSMutableArray array];
    for (NSString *ext in @[@"glb", @"fbx", @"kn5", @"zip", @"7z", @"rar"]) {
        UTType *t = [UTType typeWithFilenameExtension:ext];
        if (t) [types addObject:t];
    }
    if (types.count == 0) [types addObject:UTTypeData];
    UIDocumentPickerViewController *picker =
        [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:types asCopy:YES];
    picker.delegate = g_delegate;
    picker.allowsMultipleSelection = NO;
    [UnityGetGLViewController() presentViewController:picker animated:YES completion:nil];
}

// returns the pending open-in/picked path once, then clears it
extern "C" const char *PR_PendingImport(void) {
    NSString *p = [NSUserDefaults.standardUserDefaults stringForKey:@"PRPendingImport"];
    if (!p) return NULL;
    [NSUserDefaults.standardUserDefaults removeObjectForKey:@"PRPendingImport"];
    return strdup(p.UTF8String);
}

@interface CarImportAppController : UnityAppController
@end
// The app runs on the UIScene life cycle (UnityScene), where iOS hands URLs to
// the scene delegate, not to application:openURL:. Without this the Spotify
// callback is lost, no session is saved and every tap authorizes again.
static IMP g_origOpenContexts;
static void PR_OpenURLContexts(id self, SEL _cmd, UIScene *scene, NSSet<UIOpenURLContext *> *contexts) API_AVAILABLE(ios(13.0)) {
    NSMutableSet<UIOpenURLContext *> *rest = [NSMutableSet set];
    for (UIOpenURLContext *c in contexts)
        if (!PR_SpotifyHandleURL(c.URL.absoluteString.UTF8String)) [rest addObject:c];
    if (rest.count && g_origOpenContexts)
        ((void (*)(id, SEL, UIScene *, NSSet *))g_origOpenContexts)(self, _cmd, scene, rest);
}

static void PR_HookSceneURLs(void) {
    if (@available(iOS 13.0, *)) {
        Class cls = NSClassFromString(@"UnityScene");
        SEL sel = @selector(scene:openURLContexts:);
        if (!cls) { NSLog(@"PR: UnityScene not found, Spotify callback not hooked"); return; }
        Method m = class_getInstanceMethod(cls, sel);
        IMP orig = m ? method_getImplementation(m) : NULL;
        if (!class_addMethod(cls, sel, (IMP)PR_OpenURLContexts, "v@:@@")) method_setImplementation(m, (IMP)PR_OpenURLContexts);
        g_origOpenContexts = orig;
    }
}

@implementation CarImportAppController
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)launchOptions {
    PR_HookSceneURLs();
    return [super application:application didFinishLaunchingWithOptions:launchOptions];
}
- (BOOL)application:(UIApplication *)application openURL:(NSURL *)url
            options:(NSDictionary<UIApplicationOpenURLOptionsKey, id> *)options {
    if (url.isFileURL) {
        ReportPicked(CopyToDocuments(url));
        return YES;
    }
    if (PR_SpotifyHandleURL(url.absoluteString.UTF8String)) return YES;
    return [super application:application openURL:url options:options];
}
@end
IMPL_APP_CONTROLLER_SUBCLASS(CarImportAppController)
