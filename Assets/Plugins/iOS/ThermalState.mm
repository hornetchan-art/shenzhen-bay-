// iOS thermal state and Low Power Mode for the game's frame-rate guard and HUD
// (NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical). When the phone gets hot,
// iOS lowers the CPU and GPU clocks; the game lowers its quality before that happens.
// Also the launch arguments (LaunchArgs.cs): IL2CPP's Environment.GetCommandLineArgs() does not see
// the ones simctl passes in the iOS Simulator.
#import <Foundation/Foundation.h>
#include <string.h>

extern "C" int PR_ThermalState(void) {
    return (int)[[NSProcessInfo processInfo] thermalState];
}

extern "C" int PR_LowPowerMode(void) {
    return [[NSProcessInfo processInfo] isLowPowerModeEnabled] ? 1 : 0;
}

// the arguments joined by newlines, UTF-8, into buf (len bytes, NUL-terminated); returns the full length
extern "C" int PR_LaunchArgs(char *buf, int len) {
    NSString *s = [[[NSProcessInfo processInfo] arguments] componentsJoinedByString:@"\n"];
    const char *u = s.UTF8String;
    if (u == NULL) return 0;
    int n = (int)strlen(u);
    if (buf != NULL && len > 0) { int m = n < len - 1 ? n : len - 1; memcpy(buf, u, m); buf[m] = 0; }
    return n;
}
