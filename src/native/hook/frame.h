#pragma once
#include <windows.h>
#include "../common/shared.h"
#include "limiter.h"
// Sınırlayıcı ve kare süresi kaydı: tüm API'ler (DX, GL, Vulkan) için ortak.
static GkShared* g_shared;
static Limiter g_limiter;
static SRWLOCK g_lock = SRWLOCK_INIT;
static LONGLONG g_last;

// Uygulama hâlâ çalışıyor mu? (DWORD farkı sayaç başa dönse de doğrudur)
static bool AppAlive() { return g_shared && GetTickCount() - (DWORD)g_shared->heartbeat < GK_HEARTBEAT_MS; }

static bool Connect() {
    if (g_shared) return true;
    static ULONGLONG retry;
    if (GetTickCount64() < retry) return false;
    retry = GetTickCount64() + 1000;
    HANDLE map = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, GK_SHARED_NAME);
    if (!map) return false;
    g_shared = (GkShared*)MapViewOfFile(map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(GkShared));
    CloseHandle(map);
    if (g_shared && g_shared->version != 1) { UnmapViewOfFile(g_shared); g_shared = nullptr; }
    return g_shared != nullptr;
}

// Bu program "hariç tutulanlar" listesinde mi? Listedeyse OSD, sınırlayıcı ve ölçüm çalışmaz. Saniyede bir bakılır.
static bool Excluded() {
    static ULONGLONG at; static bool result;
    if (!g_shared || GetTickCount64() < at) return result;
    at = GetTickCount64() + 1000;
    wchar_t path[MAX_PATH] = {}, key[MAX_PATH + 2] = {};
    GetModuleFileNameW(nullptr, path, MAX_PATH - 1);
    const wchar_t* slash = wcsrchr(path, L'\\');
    key[0] = L'|'; lstrcpyW(key + 1, slash ? slash + 1 : path); lstrcatW(key, L"|");
    const size_t n = wcslen(key);
    bool found = false;
    for (size_t i = 0; i + n <= GK_EXCLUDE_CHARS && g_shared->excluded[i]; i++)
        if (!_wcsnicmp(g_shared->excluded + i, key, n)) { found = true; break; }
    return result = found;
}

static double LimitFps() { return g_shared->limiterOn && AppAlive() ? g_shared->fpsLimitMilli / 1000.0 : 0.0; }

// Sunum çağrısı döndükten sonra. Düşük gecikme: oyun sonraki karenin girdisini beklemeden SONRA okur.
static void AfterPresent() {
    AcquireSRWLockExclusive(&g_lock);
    if (g_shared && !Excluded() && !g_shared->flatPacing) g_limiter.Wait(LimitFps());
    ReleaseSRWLockExclusive(&g_lock);
}

// Sunumdan önce: kare süresi kaydı (ve düz frametime seçiliyse bekleme).
static void OnFrame(int api) {
    AcquireSRWLockExclusive(&g_lock);
    if (Connect() && !Excluded()) {
        if (g_shared->flatPacing) g_limiter.Wait(LimitFps());      // kare hazır, gönderilmeden önce tutulur
        LONGLONG now = Limiter::Now();
        static DWORD fg; static ULONGLONG fgAt;               // ön plan penceresi her karede değil, 100 ms'de bir
        if (GetTickCount64() >= fgAt) {
            fgAt = GetTickCount64() + 100;
            GetWindowThreadProcessId(GetForegroundWindow(), &fg);
        }
        if (fg == GetCurrentProcessId() && g_last) {
            InterlockedExchange(&g_shared->activePid, (LONG)fg);
            InterlockedExchange(&g_shared->api, (LONG)api);
            LONG i = g_shared->head;
            g_shared->frametimeMs[(ULONG)i % GK_FRAMES] = (float)((now - g_last) * 1000.0 / g_limiter.Freq());
            InterlockedExchange(&g_shared->head, i + 1);
        }
        g_last = now;
    }
    ReleaseSRWLockExclusive(&g_lock);
}
// Önce OSD çizilir, sonra sınırlayıcı bekler. İkisi birbirinden bağımsızdır.
