#import <Cocoa/Cocoa.h>
#import <objc/runtime.h>
#import <dlfcn.h>
#include <spawn.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#define DYLD_INTERPOSE(_replacement, _replacee) \
    __attribute__((used)) static struct { const void *replacement; const void *replacee; } _interpose_##_replacee \
    __attribute__((section("__DATA,__interpose"))) = { (const void *)(unsigned long)&_replacement, (const void *)(unsigned long)&_replacee };

static int bb_ends_with(const char *str, const char *suffix) {
    if (!str || !suffix) return 0;
    size_t slen = strlen(str);
    size_t suflen = strlen(suffix);
    if (slen < suflen) return 0;
    return strcmp(str + slen - suflen, suffix) == 0;
}

static const char *bb_redirect_wine_path(const char *path) {
    if (path && bb_ends_with(path, "/x86_64-unix/wine")) {
        const char *target = getenv("BB_MINECRAFT_EXEC");
        if (target && target[0] != '\0' && access(target, X_OK) == 0) {
            return target;
        }
    }
    return path;
}

static int bb_execve(const char *path, char *const argv[], char *const envp[]) {
    return execve(bb_redirect_wine_path(path), argv, envp);
}
DYLD_INTERPOSE(bb_execve, execve)

static int bb_execv(const char *path, char *const argv[]) {
    return execv(bb_redirect_wine_path(path), argv);
}
DYLD_INTERPOSE(bb_execv, execv)

static int bb_execvp(const char *file, char *const argv[]) {
    return execvp(bb_redirect_wine_path(file), argv);
}
DYLD_INTERPOSE(bb_execvp, execvp)

static int bb_posix_spawn(pid_t *pid, const char *path,
                          const posix_spawn_file_actions_t *file_actions,
                          const posix_spawnattr_t *attrp,
                          char *const argv[], char *const envp[]) {
    return posix_spawn(pid, bb_redirect_wine_path(path), file_actions, attrp, argv, envp);
}
DYLD_INTERPOSE(bb_posix_spawn, posix_spawn)

static NSString *gAppName = nil;
static BOOL gLsApplied = NO;
static int gLsRetries = 0;

static NSString *bb_target_name(void) {
    if (!gAppName) {
        const char *env = getenv("BB_APP_NAME");
        if (env && env[0] != '\0') {
            gAppName = [[NSString alloc] initWithUTF8String:env];
        } else {
            gAppName = @"Minecraft";
        }
    }
    return gAppName;
}

static BOOL bb_is_wine_name(NSString *s) {
    if (!s || s.length == 0) return YES;
    NSString *lower = [s lowercaseString];
    return [lower isEqualToString:@"wine"] ||
           [lower isEqualToString:@"wine-preloader"] ||
           [lower isEqualToString:@"wine staging"];
}

// --- BedrockBoot menu actions ---
@interface BBMenuHandler : NSObject
+ (instancetype)shared;
- (void)showLauncher:(id)sender;
- (void)quitGame:(id)sender;
@end

@implementation BBMenuHandler
+ (instancetype)shared {
    static BBMenuHandler *inst = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{ inst = [[BBMenuHandler alloc] init]; });
    return inst;
}

- (void)showLauncher:(id)sender {
    const char *signalFile = getenv("BB_SHOW_LAUNCHER_FILE");
    if (signalFile && signalFile[0] != '\0') {
        FILE *f = fopen(signalFile, "w");
        if (f) {
            fputs("show", f);
            fclose(f);
        }
    }

    const char *pidStr = getenv("BB_LAUNCHER_PID");
    pid_t pid = (pidStr && pidStr[0] != '\0') ? (pid_t)atoi(pidStr) : 0;
    if (pid > 0) {
        NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:pid];
        if (app) {
            if (@available(macOS 14.0, *)) {
                [app unhide];
                [app activateWithOptions:NSApplicationActivateAllWindows];
            } else {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
                [app activateWithOptions:NSApplicationActivateIgnoringOtherApps | NSApplicationActivateAllWindows];
#pragma clang diagnostic pop
            }
        }
    }

    const char *launcherApp = getenv("BB_LAUNCHER_APP");
    if (launcherApp && launcherApp[0] != '\0') {
        NSTask *task = [[NSTask alloc] init];
        task.executableURL = [NSURL fileURLWithPath:@"/usr/bin/open"];
        task.arguments = @[@"-a", [NSString stringWithUTF8String:launcherApp]];
        task.standardOutput = [NSFileHandle fileHandleWithNullDevice];
        task.standardError = [NSFileHandle fileHandleWithNullDevice];
        [task launchAndReturnError:nil];
        return;
    }

    if (pid > 0) {
        NSString *script = [NSString stringWithFormat:
            @"tell application \"System Events\" to set frontmost of first process whose unix id is %d to true",
            (int)pid];
        NSTask *task = [[NSTask alloc] init];
        task.executableURL = [NSURL fileURLWithPath:@"/usr/bin/osascript"];
        task.arguments = @[@"-e", script];
        task.standardOutput = [NSFileHandle fileHandleWithNullDevice];
        task.standardError = [NSFileHandle fileHandleWithNullDevice];
        [task launchAndReturnError:nil];
        return;
    }

    NSArray<NSRunningApplication *> *apps =
        [NSRunningApplication runningApplicationsWithBundleIdentifier:@"com.roundstudio.bedrockboot"];
    if (apps.count > 0) {
        [apps.firstObject unhide];
        [apps.firstObject activateWithOptions:NSApplicationActivateAllWindows];
    }
}

- (void)quitGame:(id)sender {
    [NSApp terminate:nil];
}
@end

// --- NSProcessInfo processName ---
static NSString *(*orig_processName)(id, SEL) = NULL;
static NSString *bb_processName(id self, SEL _cmd) {
    NSString *orig = orig_processName ? orig_processName(self, _cmd) : nil;
    if (bb_is_wine_name(orig)) {
        return bb_target_name();
    }
    return orig;
}

// --- NSBundle objectForInfoDictionaryKey: ---
static id (*orig_objForKey)(id, SEL, NSString *) = NULL;
static id bb_objForKey(id self, SEL _cmd, NSString *key) {
    id val = orig_objForKey ? orig_objForKey(self, _cmd, key) : nil;
    if (self == [NSBundle mainBundle] &&
        ([key isEqualToString:@"CFBundleName"] || [key isEqualToString:@"CFBundleDisplayName"])) {
        if (![val isKindOfClass:[NSString class]] || bb_is_wine_name((NSString *)val)) {
            return bb_target_name();
        }
    }
    return val;
}

// --- Menu patching ---
static void bb_fix_menu(NSMenu *menu) {
    if (!menu || menu.numberOfItems == 0) return;
    NSString *name = bb_target_name();
    NSMenuItem *appItem = [menu itemAtIndex:0];
    if (appItem) {
        if (bb_is_wine_name(appItem.title)) {
            appItem.title = name;
        }
        NSMenu *sub = appItem.submenu;
        if (sub) {
            if (bb_is_wine_name(sub.title)) {
                sub.title = name;
            }
            for (NSMenuItem *item in sub.itemArray) {
                NSString *t = item.title;
                if ([t rangeOfString:@"Wine" options:NSCaseInsensitiveSearch].location != NSNotFound) {
                    item.title = [t stringByReplacingOccurrencesOfString:@"wine"
                                                              withString:name
                                                                 options:NSCaseInsensitiveSearch
                                                                   range:NSMakeRange(0, t.length)];
                }
            }
        }
    }

    // Add top-level "BedrockBoot" menu once
    BOOL hasBB = NO;
    for (NSMenuItem *item in menu.itemArray) {
        if ([item.title isEqualToString:@"BedrockBoot"]) {
            hasBB = YES;
            break;
        }
    }
    if (!hasBB) {
        NSMenu *bbMenu = [[NSMenu alloc] initWithTitle:@"BedrockBoot"];
        BBMenuHandler *handler = [BBMenuHandler shared];

        NSMenuItem *showItem = [[NSMenuItem alloc] initWithTitle:@"显示 BedrockBoot"
                                                          action:@selector(showLauncher:)
                                                   keyEquivalent:@""];
        showItem.target = handler;
        [bbMenu addItem:showItem];

        [bbMenu addItem:[NSMenuItem separatorItem]];

        NSMenuItem *quitItem = [[NSMenuItem alloc] initWithTitle:@"结束 Minecraft"
                                                          action:@selector(quitGame:)
                                                   keyEquivalent:@""];
        quitItem.target = handler;
        [bbMenu addItem:quitItem];

        NSMenuItem *infoItem = [[NSMenuItem alloc] initWithTitle:@"BedrockBoot for macOS"
                                                          action:nil
                                                   keyEquivalent:@""];
        infoItem.enabled = NO;
        [bbMenu addItem:[NSMenuItem separatorItem]];
        [bbMenu addItem:infoItem];

        NSMenuItem *topItem = [[NSMenuItem alloc] initWithTitle:@"BedrockBoot"
                                                         action:nil
                                                  keyEquivalent:@""];
        topItem.submenu = bbMenu;
        [menu addItem:topItem];
    }
}

static void (*orig_setMainMenu)(id, SEL, NSMenu *) = NULL;
static void bb_setMainMenu(id self, SEL _cmd, NSMenu *menu) {
    bb_fix_menu(menu);
    if (orig_setMainMenu) orig_setMainMenu(self, _cmd, menu);
    bb_fix_menu(menu);
}

static BOOL bb_apply_ls_display_name(void) {
    typedef CFTypeRef (*GetASNFunc)(void);
    typedef OSStatus (*SetInfoFunc)(int, CFTypeRef, CFStringRef, CFTypeRef, CFDictionaryRef *);

    void *h = dlopen("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", RTLD_LAZY);
    if (!h) return NO;

    GetASNFunc getASN = (GetASNFunc)dlsym(h, "_LSGetCurrentApplicationASN");
    SetInfoFunc setInfo = (SetInfoFunc)dlsym(h, "_LSSetApplicationInformationItem");
    CFStringRef *displayKeyPtr = (CFStringRef *)dlsym(h, "_kLSDisplayNameKey");
    if (!getASN || !setInfo) return NO;

    CFTypeRef asn = getASN();
    if (!asn) return NO;

    CFStringRef nameRef = (__bridge CFStringRef)bb_target_name();
    OSStatus s1 = (displayKeyPtr && *displayKeyPtr)
        ? setInfo(-2, asn, *displayKeyPtr, nameRef, NULL)
        : -1;
    OSStatus s2 = setInfo(-2, asn, kCFBundleNameKey, nameRef, NULL);
    // Only consider done once a foreground (Dock-visible) app has accepted both keys.
    if (s1 == 0 && s2 == 0 && NSApp && [NSApp activationPolicy] == NSApplicationActivationPolicyRegular) {
        return YES;
    }
    return NO;
}

static void bb_schedule_ls_retry(void) {
    if (gLsApplied || gLsRetries > 200) return;
    gLsRetries++;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.5 * NSEC_PER_SEC)),
                   dispatch_get_main_queue(), ^{
        if (bb_apply_ls_display_name()) {
            gLsApplied = YES;
        } else {
            bb_schedule_ls_retry();
        }
        if (NSApp) {
            bb_fix_menu([NSApp mainMenu]);
        }
    });
}

// --- NSApplication setActivationPolicy: ---
static BOOL (*orig_setActivationPolicy)(id, SEL, NSApplicationActivationPolicy) = NULL;
static BOOL bb_setActivationPolicy(id self, SEL _cmd, NSApplicationActivationPolicy policy) {
    BOOL ok = orig_setActivationPolicy ? orig_setActivationPolicy(self, _cmd, policy) : NO;
    if (bb_apply_ls_display_name()) gLsApplied = YES;
    dispatch_async(dispatch_get_main_queue(), ^{
        if (bb_apply_ls_display_name()) gLsApplied = YES;
        bb_fix_menu([NSApp mainMenu]);
    });
    return ok;
}

static void bb_swizzle(Class cls, SEL sel, IMP newImp, IMP *origOut) {
    if (!cls) return;
    Method m = class_getInstanceMethod(cls, sel);
    if (!m) return;
    *origOut = method_getImplementation(m);
    method_setImplementation(m, newImp);
}

__attribute__((constructor))
static void bb_appname_init(void) {
    @autoreleasepool {
        // Only hook actual Wine GUI loader processes, never wineserver or wrapper scripts.
        const char *exe = [[[NSBundle mainBundle] executablePath] UTF8String];
        if (!exe || (!strstr(exe, "x86_64-unix/wine") &&
                     !strstr(exe, "Minecraft.app/Contents/MacOS/Minecraft"))) {
            return;
        }

        bb_swizzle([NSProcessInfo class], @selector(processName),
                   (IMP)bb_processName, (IMP *)&orig_processName);
        bb_swizzle([NSBundle class], @selector(objectForInfoDictionaryKey:),
                   (IMP)bb_objForKey, (IMP *)&orig_objForKey);
        bb_swizzle([NSApplication class], @selector(setMainMenu:),
                   (IMP)bb_setMainMenu, (IMP *)&orig_setMainMenu);
        bb_swizzle([NSApplication class], @selector(setActivationPolicy:),
                   (IMP)bb_setActivationPolicy, (IMP *)&orig_setActivationPolicy);

        bb_schedule_ls_retry();

        NSNotificationCenter *nc = [NSNotificationCenter defaultCenter];
        [nc addObserverForName:NSApplicationDidFinishLaunchingNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(NSNotification *note) {
                        if (bb_apply_ls_display_name()) gLsApplied = YES;
                        bb_fix_menu([NSApp mainMenu]);
                    }];
        [nc addObserverForName:NSApplicationDidBecomeActiveNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(NSNotification *note) {
                        if (bb_apply_ls_display_name()) gLsApplied = YES;
                        bb_fix_menu([NSApp mainMenu]);
                    }];
    }
}
