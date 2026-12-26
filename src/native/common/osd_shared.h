#pragma once
#include <stdint.h>
// Uygulama harfleri bir kez "harf tablosuna" (atlas) çizer; her güncellemede yalnızca dörtgen listesi gönderir.
// Oyun içi DLL bunları ekran kartında çizer. C# tarafı (OsdPublisher.cs) aynı düzeni kullanır.
#define GK_OSD_NAME L"Local\\GpuKontrol.Osd.v3"
#define GK_ATLAS 1024                 // atlas kenarı (BGRA, önceden çarpılmış)
#define GK_QUADS_MAX 2048
#define GK_GRAPH_SAMPLES 120          // OsdStats.cs'deki grafik örnek sayısıyla aynı
#define GK_QUAD_FOLLOW 1              // grafiğin son noktasını izleyen "x ms" yazısı; x,y yazının köşesine göre
#pragma pack(push, 4)
struct GkQuad {
    int16_t x, y, w, h, u, v;         // hedef (OSD köşesine göre) ve atlas konumu
    uint32_t color;                   // 0xAARRGGBB, önceden çarpılmış
    uint32_t flags;
};
struct GkOsd {
    volatile long seq;                // yazarken tek, bitince çift
    int32_t atlasVersion;
    int32_t width, height;
    int32_t anchor;                   // bit0: sağa, bit1: alta yasla
    int32_t marginX, marginY;
    int32_t quadCount;
    int32_t graphX, graphY, graphW, graphH;   // graphW = 0: grafik yok
    uint32_t graphColor;
    int32_t labelW, labelH;
    GkQuad quads[GK_QUADS_MAX];
    uint8_t atlas[GK_ATLAS * GK_ATLAS * 4];
};
#pragma pack(pop)
