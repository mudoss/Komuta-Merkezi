#pragma once
#include <windows.h>
#include <stdint.h>
// Uygulama (C#) ile oyun içi DLL arasındaki paylaşımlı bellek. C# tarafı aynı düzeni kullanmalı.
#define GK_SHARED_NAME L"Local\\GpuKontrol.Shared.v1"
#define GK_FRAMES 2048
#define GK_EXCLUDE_CHARS 1024  // hariç tutulanlar: "|a.exe|b.exe|"
#define GK_HEARTBEAT_MS 5000u  // uygulama bu kadar süre ses vermezse (çökme) oyun OSD ve sınırlayıcıyı bırakır
#pragma pack(push, 4)
struct GkShared {
    uint32_t version;            // 1
    volatile LONG limiterOn;     // OSD'den bağımsız
    volatile LONG fpsLimitMilli; // 60 FPS = 60000
    volatile LONG osdOn;
    volatile LONG activePid;     // ölçümleri yazan (ön plandaki) oyun
    volatile LONG head;          // toplam yazılan kare sayısı
    volatile LONG api;           // grafik API: 9, 10, 11, 12 = Direct3D; 20 = OpenGL; 30 = Vulkan
    float frametimeMs[GK_FRAMES];
    volatile LONG heartbeat;     // uygulamanın yazdığı GetTickCount değeri
    wchar_t excluded[GK_EXCLUDE_CHARS];
    volatile LONG flatPacing;    // 0: düşük gecikme (sunumdan sonra bekle), 1: düz frametime (sunumdan önce bekle)
};
#pragma pack(pop)
