#import <UIKit/UIKit.h>
#import <dlfcn.h>
#import <stdlib.h>
#import <string.h>

typedef int (*InitializeClr)(const char *, const char *, int, const char **, const char **, void **, unsigned *);
typedef int (*CreateDelegate)(void *, unsigned, const char *, const char *, const char *, void **);
typedef char *(*InvokeManager)(const char *, const char *);
typedef void (*FreeReply)(char *);

static InvokeManager invokeManager;
static FreeReply freeReply;
static BOOL initializationAttempted;

// Called on the Metal view thread. CoreCLR stays loaded for the process lifetime.
static NSString *InitializeManager(void)
{
    if (invokeManager) return nil;
    if (initializationAttempted) return @"Restart the app before retrying CoreCLR initialization.";
    initializationAttempted = YES;

    NSBundle *bundle = NSBundle.mainBundle;
    NSString *frameworks = bundle.privateFrameworksPath;
    NSString *managed = [bundle.bundlePath stringByAppendingPathComponent:@"managed"];
    NSMutableArray<NSString *> *assemblies = [NSMutableArray array];
    NSArray<NSString *> *files = [[NSFileManager defaultManager] contentsOfDirectoryAtPath:managed error:NULL];
    for (NSString *name in [files sortedArrayUsingSelector:@selector(compare:)]) {
        if ([name.pathExtension isEqualToString:@"dll"])
            [assemblies addObject:[managed stringByAppendingPathComponent:name]];
    }
    if (![[NSFileManager defaultManager] fileExistsAtPath:[managed stringByAppendingPathComponent:@"System.Private.CoreLib.dll"]])
        return @"System.Private.CoreLib.dll is missing from the app bundle.";

    setenv("DOTNET_ReadyToRun", "0", 1);
    setenv("DOTNET_TieredCompilation", "0", 1);
    void *library = dlopen([frameworks stringByAppendingPathComponent:@"libcoreclr.dylib"].fileSystemRepresentation,
                           RTLD_NOW | RTLD_LOCAL);
    if (!library) return [NSString stringWithFormat:@"CoreCLR could not load: %s", dlerror()];
    InitializeClr initialize = (InitializeClr)dlsym(library, "coreclr_initialize");
    CreateDelegate createDelegate = (CreateDelegate)dlsym(library, "coreclr_create_delegate");
    if (!initialize || !createDelegate) return @"CoreCLR hosting exports are missing.";

    NSString *tpa = [assemblies componentsJoinedByString:@":"];
    NSString *nativeSearch = [frameworks stringByAppendingString:@":"];
    NSString *appBase = [managed stringByAppendingString:@"/"];
    const char *keys[] = {"TRUSTED_PLATFORM_ASSEMBLIES", "APP_PATHS", "NATIVE_DLL_SEARCH_DIRECTORIES", "APP_CONTEXT_BASE_DIRECTORY"};
    const char *values[] = {tpa.UTF8String, managed.UTF8String, nativeSearch.UTF8String, appBase.UTF8String};
    void *host = NULL;
    unsigned domain = 0;
    int result = initialize(bundle.executablePath.fileSystemRepresentation, "StArray.ModManager", 4, keys, values, &host, &domain);
    if (result < 0) return [NSString stringWithFormat:@"coreclr_initialize failed (0x%08x)", (unsigned)result];

    const char *assembly = "StArray.ModManager.iOS";
    const char *type = "StArray.ModManager.iOS.IosEntry";
    void *invoke = NULL;
    void *release = NULL;
    result = createDelegate(host, domain, assembly, type, "Draw", &invoke);
    if (result >= 0) result = createDelegate(host, domain, assembly, type, "Free", &release);
    if (result < 0 || !invoke || !release)
        return [NSString stringWithFormat:@"Manager bridge could not load (0x%08x)", (unsigned)result];
    invokeManager = (InvokeManager)invoke;
    freeReply = (FreeReply)release;
    return nil;
}

#import "MetalPanel.h"

@interface AppDelegate : UIResponder <UIApplicationDelegate>
@end
@implementation AppDelegate
@end

@interface ManagerScene : UIResponder <UIWindowSceneDelegate>
@property(nonatomic, strong) UIWindow *window;
@end

@implementation ManagerScene
- (void)scene:(UIScene *)scene willConnectToSession:(UISceneSession *)session
    options:(UISceneConnectionOptions *)options
{
    if (![scene isKindOfClass:UIWindowScene.class]) return;
    self.window = [[UIWindow alloc] initWithWindowScene:(UIWindowScene *)scene];
    self.window.rootViewController = [ManagerViewController new];
    [self.window makeKeyAndVisible];
}
@end

int main(int argc, char **argv)
{
    @autoreleasepool {
        return UIApplicationMain(argc, argv, nil, NSStringFromClass(AppDelegate.class));
    }
}
