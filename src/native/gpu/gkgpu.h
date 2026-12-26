#pragma once
#include <stdint.h>
// AMD (ADLX) ve NVIDIA (NVML) üzerinde ince bir C arayüzü. C# tarafı P/Invoke ile çağırır.
#define GK_API extern "C" __declspec(dllexport)
#define GK_FAN_POINTS 8
enum GkMask { GK_MIN_CLOCK = 1, GK_MAX_CLOCK = 2, GK_VOLTAGE = 4, GK_VRAM_CLOCK = 8, GK_POWER = 16, GK_FAN_CURVE = 32, GK_ZERO_RPM = 64, GK_TEMP_LIMIT = 128, GK_LOCK_CLOCK = 256 };
#pragma pack(push, 4)
struct GkCaps {
    char name[128];
    int32_t gfx, vram, fan, power, zeroRpm;      // 1 = bu donanım/sürücü destekliyor
    int32_t minClockLo, minClockHi, maxClockLo, maxClockHi, voltLo, voltHi;
    int32_t vramLo, vramHi, powerLo, powerHi, fanSpeedLo, fanSpeedHi, fanTempLo, fanTempHi;
    int32_t temp, tempLo, tempHi, lock, lockLo, lockHi;   // yalnızca NVIDIA: sıcaklık limiti, saat tavanı
    int32_t nvidia;                              // 1: saatler ofsettir; min saat, voltaj ve donanım eğrisi yok
};
struct GkState {
    int32_t minClock, maxClock, voltage, vramClock, powerLimit, zeroRpm;
    int32_t fanCount, fanTemp[GK_FAN_POINTS], fanSpeed[GK_FAN_POINTS];
    int32_t tempLimit, lockClock;                // 0: bilinmiyor / tavan yok
};
#pragma pack(pop)
GK_API int gk_init();                                        // GPU sayısı, <0 hata
GK_API void gk_shutdown();
GK_API int gk_caps(int gpu, GkCaps* out);                    // 0 tamam
GK_API int gk_read(int gpu, GkState* out, int defaults);     // defaults=1: sürücü varsayılanları
GK_API int gk_apply(int gpu, const GkState* in, int mask);   // dönen: başarısız alanların maskesi (0 = hepsi tamam)
GK_API int gk_reset(int gpu);                                // tüm ayarları varsayılana al, başarısız alan maskesi
