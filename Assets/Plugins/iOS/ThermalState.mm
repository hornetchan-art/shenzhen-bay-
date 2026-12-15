// iOS thermal state and Low Power Mode for the game's frame-rate guard and HUD
// (NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical). When the phone gets hot,
// iOS lowers the CPU and GPU clocks; the game lowers its quality before that happens.
#import <Foundation/Foundation.h>

extern "C" int PR_ThermalState(void) {
    return (int)[[NSProcessInfo processInfo] thermalState];
}

extern "C" int PR_LowPowerMode(void) {
    return [[NSProcessInfo processInfo] isLowPowerModeEnabled] ? 1 : 0;
}
