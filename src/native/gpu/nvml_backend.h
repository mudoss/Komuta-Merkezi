#pragma once
// NVIDIA arka ucu (NVML; sürücüyle gelen nvml.dll çalışma anında yüklenir, SDK gerekmez). DENEYSEL: gerçek kartta denenmedi.
// GkState karşılıkları: maxClock = çekirdek saat OFSETİ, vramClock = bellek saat OFSETİ (MHz),
// powerLimit = varsayılana göre yüzde fark, fanSpeed -1 = otomatik fan. Min saat ve voltaj yoktur.
#include <windows.h>
#include <string.h>
#include "gkgpu.h"

namespace nv {
typedef void* Dev;
#define NV_FUNCS(X) \
    X(nvmlInit_v2, ()) X(nvmlShutdown, ()) X(nvmlDeviceGetCount_v2, (unsigned*)) X(nvmlDeviceGetHandleByIndex_v2, (unsigned, Dev*)) \
    X(nvmlDeviceGetName, (Dev, char*, unsigned)) \
    X(nvmlDeviceGetTemperatureThreshold, (Dev, int, unsigned*)) X(nvmlDeviceSetTemperatureThreshold, (Dev, int, int*)) \
    X(nvmlDeviceSetGpuLockedClocks, (Dev, unsigned, unsigned)) X(nvmlDeviceResetGpuLockedClocks, (Dev)) \
    X(nvmlDeviceGetSupportedMemoryClocks, (Dev, unsigned*, unsigned*)) X(nvmlDeviceGetSupportedGraphicsClocks, (Dev, unsigned, unsigned*, unsigned*)) \
    X(nvmlDeviceGetPowerManagementLimit, (Dev, unsigned*)) X(nvmlDeviceGetPowerManagementDefaultLimit, (Dev, unsigned*)) \
    X(nvmlDeviceGetPowerManagementLimitConstraints, (Dev, unsigned*, unsigned*)) X(nvmlDeviceSetPowerManagementLimit, (Dev, unsigned)) \
    X(nvmlDeviceGetGpcClkVfOffset, (Dev, int*)) X(nvmlDeviceSetGpcClkVfOffset, (Dev, int)) X(nvmlDeviceGetGpcClkMinMaxVfOffset, (Dev, int*, int*)) \
    X(nvmlDeviceGetMemClkVfOffset, (Dev, int*)) X(nvmlDeviceSetMemClkVfOffset, (Dev, int)) X(nvmlDeviceGetMemClkMinMaxVfOffset, (Dev, int*, int*)) \
    X(nvmlDeviceGetNumFans, (Dev, unsigned*)) X(nvmlDeviceGetMinMaxFanSpeed, (Dev, unsigned*, unsigned*)) \
    X(nvmlDeviceGetFanControlPolicy_v2, (Dev, unsigned, unsigned*)) X(nvmlDeviceSetFanControlPolicy, (Dev, unsigned, unsigned)) \
    X(nvmlDeviceGetTargetFanSpeed, (Dev, unsigned, unsigned*)) X(nvmlDeviceSetFanSpeed_v2, (Dev, unsigned, unsigned))
#define X(n, a) static int (*n) a;           // eski sürücüde eksik olan işlev nullptr kalır
NV_FUNCS(X)
#undef X
const unsigned POLICY_AUTO = 0, POLICY_MANUAL = 1;
const int CURVE_POINTS = 5;
static HMODULE lib; static unsigned count;
const int T_MIN = 4, T_CURRENT = 5, T_MAX = 6;             // NVML_TEMPERATURE_THRESHOLD_ACOUSTIC_*
static unsigned firstTemp[64], locked[64];                  // NVML varsayılan limiti ve saat tavanını geri vermez
// Sürücünün desteklediği çekirdek saatlerinin en düşüğü ve en yükseği (en yüksek bellek saatinde).
static bool ClockRange(Dev d, unsigned* lo, unsigned* hi) {
    static unsigned list[512]; unsigned n = 512, mem = 0;
    if (!nvmlDeviceGetSupportedMemoryClocks || !nvmlDeviceGetSupportedGraphicsClocks || nvmlDeviceGetSupportedMemoryClocks(d, &n, list) != 0 || !n) return false;
    for (unsigned i = 0; i < n; i++) if (list[i] > mem) mem = list[i];
    n = 512;
    if (nvmlDeviceGetSupportedGraphicsClocks(d, mem, &n, list) != 0 || !n) return false;
    *lo = *hi = list[0];
    for (unsigned i = 1; i < n; i++) { if (list[i] < *lo) *lo = list[i]; if (list[i] > *hi) *hi = list[i]; }
    return *hi > *lo;
}

static int Init() {
    if (lib) return (int)count;
    lib = LoadLibraryExW(L"nvml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) return 0;                       // NVIDIA sürücüsü yok
#define X(n, a) n = (int (*) a)(void*)GetProcAddress(lib, #n);
    NV_FUNCS(X)
#undef X
    if (!nvmlInit_v2 || !nvmlDeviceGetCount_v2 || !nvmlDeviceGetHandleByIndex_v2 || !nvmlDeviceGetName || nvmlInit_v2() != 0
        || nvmlDeviceGetCount_v2(&count) != 0) { FreeLibrary(lib); lib = nullptr; count = 0; }
    return (int)count;
}
static void Shutdown() {
    if (!lib) return;
    if (nvmlShutdown) nvmlShutdown();
    FreeLibrary(lib); lib = nullptr; count = 0;
}
static bool Open(int i, Dev* d) { return i >= 0 && (unsigned)i < count && nvmlDeviceGetHandleByIndex_v2((unsigned)i, d) == 0; }
static int Percent(unsigned value, unsigned def) {
    const int diff = (int)value - (int)def;
    return (diff * 100 + (diff >= 0 ? (int)def / 2 : -(int)def / 2)) / (int)def;
}
static unsigned Fans(Dev d) { unsigned n = 0; return nvmlDeviceGetNumFans && nvmlDeviceGetNumFans(d, &n) == 0 ? n : 0; }
static bool FanControl(Dev d) {
    unsigned p;
    return Fans(d) > 0 && nvmlDeviceSetFanSpeed_v2 && nvmlDeviceSetFanControlPolicy && nvmlDeviceGetTargetFanSpeed
        && nvmlDeviceGetFanControlPolicy_v2 && nvmlDeviceGetFanControlPolicy_v2(d, 0, &p) == 0;
}

static int Caps(int i, GkCaps* c) {
    Dev d; memset(c, 0, sizeof(*c));
    if (!Open(i, &d)) return -1;
    c->nvidia = 1;
    nvmlDeviceGetName(d, c->name, sizeof(c->name) - 1);
    int lo = 0, hi = 0, v = 0;
    if (nvmlDeviceGetGpcClkVfOffset && nvmlDeviceSetGpcClkVfOffset && nvmlDeviceGetGpcClkMinMaxVfOffset
        && nvmlDeviceGetGpcClkVfOffset(d, &v) == 0 && nvmlDeviceGetGpcClkMinMaxVfOffset(d, &lo, &hi) == 0 && hi > lo)
        { c->gfx = 1; c->maxClockLo = lo; c->maxClockHi = hi; }
    if (nvmlDeviceGetMemClkVfOffset && nvmlDeviceSetMemClkVfOffset && nvmlDeviceGetMemClkMinMaxVfOffset
        && nvmlDeviceGetMemClkVfOffset(d, &v) == 0 && nvmlDeviceGetMemClkMinMaxVfOffset(d, &lo, &hi) == 0 && hi > lo)
        { c->vram = 1; c->vramLo = lo; c->vramHi = hi; }
    unsigned def = 0, pmin = 0, pmax = 0;
    if (nvmlDeviceSetPowerManagementLimit && nvmlDeviceGetPowerManagementDefaultLimit && nvmlDeviceGetPowerManagementLimitConstraints
        && nvmlDeviceGetPowerManagementDefaultLimit(d, &def) == 0 && def && nvmlDeviceGetPowerManagementLimitConstraints(d, &pmin, &pmax) == 0 && pmax > pmin)
        { c->power = 1; c->powerLo = Percent(pmin, def); c->powerHi = Percent(pmax, def); }
    unsigned tlo = 0, thi = 0, tnow = 0;
    if (nvmlDeviceGetTemperatureThreshold && nvmlDeviceSetTemperatureThreshold && nvmlDeviceGetTemperatureThreshold(d, T_CURRENT, &tnow) == 0
        && nvmlDeviceGetTemperatureThreshold(d, T_MIN, &tlo) == 0 && nvmlDeviceGetTemperatureThreshold(d, T_MAX, &thi) == 0 && thi > tlo) {
        c->temp = 1; c->tempLo = (int)tlo; c->tempHi = (int)thi;
        if (i < 64 && !firstTemp[i]) firstTemp[i] = tnow;
    }
    unsigned clo = 0, chi = 0;
    if (nvmlDeviceSetGpuLockedClocks && nvmlDeviceResetGpuLockedClocks && ClockRange(d, &clo, &chi)) { c->lock = 1; c->lockLo = (int)clo; c->lockHi = (int)chi; }
    if (FanControl(d)) {
        unsigned a = 30, b = 100;             // sürücü aralık vermezse güvenli taban %30
        if (nvmlDeviceGetMinMaxFanSpeed) { unsigned x, y; if (nvmlDeviceGetMinMaxFanSpeed(d, &x, &y) == 0 && y > x) { a = x; b = y; } }
        c->fan = 1; c->fanSpeedLo = (int)a; c->fanSpeedHi = (int)b; c->fanTempLo = 20; c->fanTempHi = 100;
    }
    return 0;
}

static int Read(int i, GkState* s, int defaults) {
    Dev d; GkCaps c; memset(s, 0, sizeof(*s));
    if (!Open(i, &d) || Caps(i, &c) != 0) return -1;
    if (c.gfx && !defaults) { int v; if (nvmlDeviceGetGpcClkVfOffset(d, &v) != 0) return -2; s->maxClock = v; }
    if (c.vram && !defaults) { int v; if (nvmlDeviceGetMemClkVfOffset(d, &v) != 0) return -2; s->vramClock = v; }
    if (c.power && !defaults) {
        unsigned now = 0, def = 0;
        if (nvmlDeviceGetPowerManagementLimit(d, &now) != 0 || nvmlDeviceGetPowerManagementDefaultLimit(d, &def) != 0 || !def) return -2;
        s->powerLimit = Percent(now, def);
    }
    if (c.temp) {
        unsigned t = i < 64 ? firstTemp[i] : 0;                 // varsayılan: ilk görülen değer
        if (!defaults && nvmlDeviceGetTemperatureThreshold(d, T_CURRENT, &t) != 0) return -2;
        s->tempLimit = (int)t;
    }
    if (c.lock && !defaults && i < 64) s->lockClock = (int)locked[i];
    if (c.fan) {
        static const int temps[CURVE_POINTS] = { 30, 50, 65, 75, 85 };
        int speed = -1;
        if (!defaults) {
            unsigned policy = POLICY_AUTO, target = 0;
            if (nvmlDeviceGetFanControlPolicy_v2(d, 0, &policy) != 0) return -2;
            if (policy == POLICY_MANUAL) { if (nvmlDeviceGetTargetFanSpeed(d, 0, &target) != 0) return -2; speed = (int)target; }
        }
        s->fanCount = CURVE_POINTS;
        for (int k = 0; k < CURVE_POINTS; k++) { s->fanTemp[k] = temps[k]; s->fanSpeed[k] = speed; }
    }
    return 0;
}

static int Apply(int i, const GkState* in, int mask) {
    Dev d; GkCaps c; int fail = 0;
    if (!Open(i, &d) || Caps(i, &c) != 0) return mask;
    fail |= mask & (GK_MIN_CLOCK | GK_VOLTAGE | GK_ZERO_RPM);   // NVML'de karşılığı yok
    if ((mask & GK_MAX_CLOCK) && !(c.gfx && in->maxClock >= c.maxClockLo && in->maxClock <= c.maxClockHi && nvmlDeviceSetGpcClkVfOffset(d, in->maxClock) == 0)) fail |= GK_MAX_CLOCK;
    if ((mask & GK_VRAM_CLOCK) && !(c.vram && in->vramClock >= c.vramLo && in->vramClock <= c.vramHi && nvmlDeviceSetMemClkVfOffset(d, in->vramClock) == 0)) fail |= GK_VRAM_CLOCK;
    if (mask & GK_POWER) {
        unsigned def = 0, lo = 0, hi = 0; bool done = false;
        if (c.power && nvmlDeviceGetPowerManagementDefaultLimit(d, &def) == 0 && nvmlDeviceGetPowerManagementLimitConstraints(d, &lo, &hi) == 0) {
            long long w = (long long)def * (100 + in->powerLimit) / 100;
            if (w < lo) w = lo;
            if (w > hi) w = hi;
            done = nvmlDeviceSetPowerManagementLimit(d, (unsigned)w) == 0;
        }
        if (!done) fail |= GK_POWER;
    }
    if (mask & GK_TEMP_LIMIT) {
        int t = in->tempLimit;
        if (!(c.temp && t >= c.tempLo && t <= c.tempHi && nvmlDeviceSetTemperatureThreshold(d, T_CURRENT, &t) == 0)) fail |= GK_TEMP_LIMIT;
    }
    if (mask & GK_LOCK_CLOCK) {
        const int top = in->lockClock; bool done = false;
        if (c.lock && top == 0) done = nvmlDeviceResetGpuLockedClocks(d) == 0;
        else if (c.lock && top >= c.lockLo && top <= c.lockHi) done = nvmlDeviceSetGpuLockedClocks(d, (unsigned)c.lockLo, (unsigned)top) == 0;
        if (!done) fail |= GK_LOCK_CLOCK;
        else if (i < 64) locked[i] = (unsigned)top;
    }
    if (mask & GK_FAN_CURVE) {
        // NVML'de donanım eğrisi yok: tüm noktalar aynı hız (sabit) ya da -1 (otomatik) olmalı.
        bool done = c.fan && in->fanCount > 0;
        for (int k = 1; done && k < in->fanCount; k++) done = in->fanSpeed[k] == in->fanSpeed[0];
        if (done) {
            const int speed = in->fanSpeed[0]; const unsigned n = Fans(d);
            for (unsigned f = 0; f < n; f++) {
                if (speed < 0) done = nvmlDeviceSetFanControlPolicy(d, f, POLICY_AUTO) == 0 && done;   // hepsini dene
                else done = done && speed >= c.fanSpeedLo && speed <= c.fanSpeedHi && nvmlDeviceSetFanSpeed_v2(d, f, (unsigned)speed) == 0;
            }
            if (!done && speed >= 0) for (unsigned f = 0; f < n; f++) nvmlDeviceSetFanControlPolicy(d, f, POLICY_AUTO);   // yarım kalırsa otomatiğe
        }
        if (!done) fail |= GK_FAN_CURVE;
    }
    return fail;
}
} // namespace nv
