#pragma once
// Paylaşımlı OSD belleğine bağlanır; tüm grafik API'leri buradan köşe listesini alır.
#include <windows.h>
#include "osd_geom.h"
#include "frame.h"

static const GkOsd* OsdMap() {
    static const GkOsd* view; static ULONGLONG retry;
    if (view || GetTickCount64() < retry) return view;
    retry = GetTickCount64() + 1000;
    if (HANDLE m = OpenFileMappingW(FILE_MAP_READ, FALSE, GK_OSD_NAME)) {
        view = (const GkOsd*)MapViewOfFile(m, FILE_MAP_READ, 0, 0, sizeof(GkOsd));
        CloseHandle(m);
    }
    return view;
}
// Bu karede çizilecek köşeler (grafik güncel). OSD yoksa nullptr.
static const OsdScene* OsdCurrent(int sw, int sh) {
    static OsdBuilder builder;
    const bool g = g_shared != nullptr;
    return builder.Build(OsdMap(), g ? g_shared->frametimeMs : nullptr, GK_FRAMES, g ? g_shared->head : 0, sw, sh);
}
