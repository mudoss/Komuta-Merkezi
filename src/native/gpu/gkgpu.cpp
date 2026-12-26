#include <windows.h>
#include <string.h>
#include "ADLXHelper.h"
#include "ISystem.h"
#include "IGPUTuning.h"
#include "IGPUManualGFXTuning.h"
#include "IGPUManualVRAMTuning.h"
#include "IGPUManualFanTuning.h"
#include "IGPUManualPowerTuning.h"
#include "gkgpu.h"
#include "nvml_backend.h"
using namespace adlx;

static ADLXHelper g_helper;
static IADLXGPUTuningServices* g_svc;
static IADLXGPUList* g_gpus;
static bool g_ready;

template<class T> struct Ref { // ADLX nesnesi için küçük RAII sarmalayıcı
    T* p = nullptr; ~Ref() { if (p) p->Release(); } T** operator&() { return &p; } T* operator->() { return p; } operator bool() const { return p; }
};
struct Tuners {
    Ref<IADLXGPU> gpu; Ref<IADLXManualGraphicsTuning2> gfx; Ref<IADLXManualVRAMTuning2> vram;
    Ref<IADLXManualGraphicsTuning2_1> gfxDef; Ref<IADLXManualVRAMTuning2_1> vramDef; // varsayılan değerler yalnızca yeni arayüzlerde
    Ref<IADLXManualFanTuning1> fan; Ref<IADLXManualPowerTuning1> power;
};
template<class T> static bool Query(IADLXInterface* i, T** out) {
    return i && ADLX_SUCCEEDED(i->QueryInterface(T::IID(), (void**)out)) && *out;
}
static bool Open(int idx, Tuners& t) {
    if (!g_ready || idx < 0 || (adlx_uint)idx >= g_gpus->Size() || !ADLX_SUCCEEDED(g_gpus->At(idx, &t.gpu))) return false;
    adlx_bool ok = false; Ref<IADLXInterface> i;
    if (ADLX_SUCCEEDED(g_svc->IsSupportedManualGFXTuning(t.gpu.p, &ok)) && ok && ADLX_SUCCEEDED(g_svc->GetManualGFXTuning(t.gpu.p, &i))) { Query(i.p, &t.gfx); Query(i.p, &t.gfxDef); }
    { Ref<IADLXInterface> v; ok = false;
      if (ADLX_SUCCEEDED(g_svc->IsSupportedManualVRAMTuning(t.gpu.p, &ok)) && ok && ADLX_SUCCEEDED(g_svc->GetManualVRAMTuning(t.gpu.p, &v))) { Query(v.p, &t.vram); Query(v.p, &t.vramDef); } }
    { Ref<IADLXInterface> f; ok = false;
      if (ADLX_SUCCEEDED(g_svc->IsSupportedManualFanTuning(t.gpu.p, &ok)) && ok && ADLX_SUCCEEDED(g_svc->GetManualFanTuning(t.gpu.p, &f))) Query(f.p, &t.fan); }
    { Ref<IADLXInterface> w; ok = false;
      if (ADLX_SUCCEEDED(g_svc->IsSupportedManualPowerTuning(t.gpu.p, &ok)) && ok && ADLX_SUCCEEDED(g_svc->GetManualPowerTuning(t.gpu.p, &w))) Query(w.p, &t.power); }
    return true;
}

static int AmdInit() {
    if (g_ready) return g_gpus->Size();
    if (!ADLX_SUCCEEDED(g_helper.Initialize())) return -1;   // AMD sürücüsü/ADLX yok
    IADLXSystem* sys = g_helper.GetSystemServices();
    if (!sys || !ADLX_SUCCEEDED(sys->GetGPUs(&g_gpus)) || !ADLX_SUCCEEDED(sys->GetGPUTuningServices(&g_svc))) {
        g_helper.Terminate(); return -2;
    }
    g_ready = true;
    return (int)g_gpus->Size();
}
static void AmdShutdown() {
    if (!g_ready) return;
    g_ready = false;
    if (g_svc) { g_svc->Release(); g_svc = nullptr; }
    if (g_gpus) { g_gpus->Release(); g_gpus = nullptr; }
    g_helper.Terminate();
}

static int AmdCaps(int idx, GkCaps* c) {
    Tuners t; memset(c, 0, sizeof(*c));
    if (!Open(idx, t)) return -1;
    const char* name = nullptr; t.gpu->Name(&name); if (name) strncpy(c->name, name, sizeof(c->name) - 1);
    ADLX_IntRange r1, r2;
    if (t.gfx) {
        c->gfx = 1;
        if (ADLX_SUCCEEDED(t.gfx->GetGPUMinFrequencyRange(&r1))) { c->minClockLo = r1.minValue; c->minClockHi = r1.maxValue; }
        if (ADLX_SUCCEEDED(t.gfx->GetGPUMaxFrequencyRange(&r1))) { c->maxClockLo = r1.minValue; c->maxClockHi = r1.maxValue; }
        if (ADLX_SUCCEEDED(t.gfx->GetGPUVoltageRange(&r1))) { c->voltLo = r1.minValue; c->voltHi = r1.maxValue; }
    }
    if (t.vram) { c->vram = 1; if (ADLX_SUCCEEDED(t.vram->GetMaxVRAMFrequencyRange(&r1))) { c->vramLo = r1.minValue; c->vramHi = r1.maxValue; } }
    if (t.power) { c->power = 1; if (ADLX_SUCCEEDED(t.power->GetPowerLimitRange(&r1))) { c->powerLo = r1.minValue; c->powerHi = r1.maxValue; } }
    if (t.fan) {
        c->fan = 1;
        if (ADLX_SUCCEEDED(t.fan->GetFanTuningRanges(&r1, &r2))) { c->fanSpeedLo = r1.minValue; c->fanSpeedHi = r1.maxValue; c->fanTempLo = r2.minValue; c->fanTempHi = r2.maxValue; }
        adlx_bool z = false; if (ADLX_SUCCEEDED(t.fan->IsSupportedZeroRPM(&z))) c->zeroRpm = z;
    }
    return 0;
}

static int ReadFan(Tuners& t, GkState* s, bool defaults) {
    Ref<IADLXManualFanTuningStateList> l;
    if (!(defaults ? ADLX_SUCCEEDED(t.fan->GetDefaultFanTuningStates(&l)) : ADLX_SUCCEEDED(t.fan->GetFanTuningStates(&l)))) return -1;
    s->fanCount = 0;
    for (adlx_uint i = 0; i < l->Size() && i < GK_FAN_POINTS; i++) {
        Ref<IADLXManualFanTuningState> st; adlx_int sp = 0, tp = 0;
        if (ADLX_SUCCEEDED(l->At(i, &st)) && ADLX_SUCCEEDED(st->GetFanSpeed(&sp)) && ADLX_SUCCEEDED(st->GetTemperature(&tp))) {
            s->fanSpeed[s->fanCount] = sp; s->fanTemp[s->fanCount] = tp; s->fanCount++;
        }
    }
    return 0;
}

static int AmdRead(int idx, GkState* s, int defaults) {
    Tuners t; memset(s, 0, sizeof(*s));
    if (!Open(idx, t)) return -1;
    adlx_int v = 0;
    if (t.gfx) {
        if (defaults) { if (!t.gfxDef) return -2; t.gfxDef->GetGPUMinFrequencyDefault(&v); s->minClock = v; t.gfxDef->GetGPUMaxFrequencyDefault(&v); s->maxClock = v; t.gfxDef->GetGPUVoltageDefault(&v); s->voltage = v; }
        else { t.gfx->GetGPUMinFrequency(&v); s->minClock = v; t.gfx->GetGPUMaxFrequency(&v); s->maxClock = v; t.gfx->GetGPUVoltage(&v); s->voltage = v; }
    }
    if (t.vram) { if (defaults) { if (!t.vramDef) return -2; t.vramDef->GetMaxVRAMFrequencyDefault(&v); } else t.vram->GetMaxVRAMFrequency(&v); s->vramClock = v; }
    if (t.power) { if (defaults) t.power->GetPowerLimitDefault(&v); else t.power->GetPowerLimit(&v); s->powerLimit = v; }
    if (t.fan) { ReadFan(t, s, defaults != 0); adlx_bool z = false; if (!defaults && ADLX_SUCCEEDED(t.fan->GetZeroRPMState(&z))) s->zeroRpm = z; }
    return 0;
}

static int AmdApply(int idx, const GkState* in, int mask) {
    Tuners t; int fail = 0;
    if (!Open(idx, t)) return mask;
    auto ok = [](ADLX_RESULT r) { return ADLX_SUCCEEDED(r); };
    if (mask & (GK_MIN_CLOCK | GK_MAX_CLOCK | GK_VOLTAGE)) {
        if (!t.gfx) fail |= mask & (GK_MIN_CLOCK | GK_MAX_CLOCK | GK_VOLTAGE);
        else {
            adlx_int curMax = 0; t.gfx->GetGPUMaxFrequency(&curMax);
            bool maxFirst = (mask & GK_MIN_CLOCK) && in->minClock > curMax;  // sıra, min>max çakışmasını önler
            auto setMax = [&] { if ((mask & GK_MAX_CLOCK) && !ok(t.gfx->SetGPUMaxFrequency(in->maxClock))) fail |= GK_MAX_CLOCK; };
            auto setMin = [&] { if ((mask & GK_MIN_CLOCK) && !ok(t.gfx->SetGPUMinFrequency(in->minClock))) fail |= GK_MIN_CLOCK; };
            if (maxFirst) { setMax(); setMin(); } else { setMin(); setMax(); }
            if ((mask & GK_VOLTAGE) && !ok(t.gfx->SetGPUVoltage(in->voltage))) fail |= GK_VOLTAGE;
        }
    }
    if ((mask & GK_VRAM_CLOCK) && !(t.vram && ok(t.vram->SetMaxVRAMFrequency(in->vramClock)))) fail |= GK_VRAM_CLOCK;
    if ((mask & GK_POWER) && !(t.power && ok(t.power->SetPowerLimit(in->powerLimit)))) fail |= GK_POWER;
    if ((mask & GK_ZERO_RPM) && !(t.fan && ok(t.fan->SetZeroRPMState(in->zeroRpm != 0)))) fail |= GK_ZERO_RPM;
    if (mask & GK_FAN_CURVE) {
        bool done = false; Ref<IADLXManualFanTuningStateList> l;
        if (t.fan && ok(t.fan->GetFanTuningStates(&l)) && (int)l->Size() == in->fanCount) {
            bool set = true;
            for (int i = 0; i < in->fanCount && set; i++) {
                Ref<IADLXManualFanTuningState> st;
                set = ok(l->At(i, &st)) && ok(st->SetFanSpeed(in->fanSpeed[i])) && ok(st->SetTemperature(in->fanTemp[i]));
            }
            adlx_int bad = -1;
            done = set && ok(t.fan->IsValidFanTuningStates(l.p, &bad)) && ok(t.fan->SetFanTuningStates(l.p));
        }
        if (!done) fail |= GK_FAN_CURVE;
    }
    return fail;
}

// Numaralandırma: önce AMD kartları (eski profiller değişmesin), sonra NVIDIA.
static int g_amd;
GK_API int gk_init() {
    const int amd = AmdInit();
    g_amd = amd > 0 ? amd : 0;
    const int total = g_amd + nv::Init();
    return total > 0 ? total : amd;                  // hiç kart yoksa ADLX hata kodu
}
GK_API void gk_shutdown() { AmdShutdown(); nv::Shutdown(); g_amd = 0; }
GK_API int gk_caps(int i, GkCaps* c) { return i < g_amd ? AmdCaps(i, c) : nv::Caps(i - g_amd, c); }
GK_API int gk_read(int i, GkState* s, int defaults) { return i < g_amd ? AmdRead(i, s, defaults) : nv::Read(i - g_amd, s, defaults); }
GK_API int gk_apply(int i, const GkState* s, int mask) { return i < g_amd ? AmdApply(i, s, mask) : nv::Apply(i - g_amd, s, mask); }

GK_API int gk_reset(int idx) {
    GkState d; if (gk_read(idx, &d, 1) != 0) return 0x7f;
    GkCaps c; gk_caps(idx, &c);
    int mask = (c.gfx ? (c.nvidia ? GK_MAX_CLOCK : GK_MIN_CLOCK | GK_MAX_CLOCK | GK_VOLTAGE) : 0) | (c.vram ? GK_VRAM_CLOCK : 0) |
               (c.power ? GK_POWER : 0) | (c.fan ? GK_FAN_CURVE : 0);
    if (c.zeroRpm) { d.zeroRpm = 1; mask |= GK_ZERO_RPM; }
    if (c.fan && d.fanCount == 0) mask &= ~GK_FAN_CURVE;
    if (c.temp && d.tempLimit > 0) mask |= GK_TEMP_LIMIT;
    if (c.lock) mask |= GK_LOCK_CLOCK;                       // 0: tavanı kaldır
    return gk_apply(idx, &d, mask);
}
