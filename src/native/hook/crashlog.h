#pragma once
// Tanılama: DLL'in yanındaki GkHook.log dosyasına kurulum adımlarını ve erişim ihlallerini yazar.
// Yalnızca kayıt tutar; hatayı yutmaz, oyunun davranışını değiştirmez.
#include <windows.h>
#include <psapi.h>

static wchar_t g_logPath[MAX_PATH];
struct LoggedModule { ULONG_PTR base; DWORD size; char name[64]; };
static LoggedModule g_modules[768];          // boşaltılan DLL'lerin adresleri de tanınsın
static volatile LONG g_moduleCount, g_faults;

static void Log(const char* text) {
    HANDLE f = CreateFileW(g_logPath, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    SYSTEMTIME t; GetLocalTime(&t);
    char line[600]; DWORD written;
    const int n = wsprintfA(line, "%02u:%02u:%02u.%03u [%lu] %.500s\r\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, GetCurrentProcessId(), text);
    WriteFile(f, line, n, &written, nullptr);
    CloseHandle(f);
}
static void RememberModules() {
    HMODULE list[512]; DWORD bytes = 0;
    if (!K32EnumProcessModules(GetCurrentProcess(), list, sizeof(list), &bytes)) return;
    DWORD n = bytes / sizeof(HMODULE); if (n > 512) n = 512;
    for (DWORD i = 0; i < n; i++) {
        MODULEINFO info; char name[64] = {};
        if (!K32GetModuleInformation(GetCurrentProcess(), list[i], &info, sizeof(info))) continue;
        K32GetModuleBaseNameA(GetCurrentProcess(), list[i], name, sizeof(name) - 1);
        bool known = false;
        for (LONG k = 0; k < g_moduleCount; k++) if (g_modules[k].base == (ULONG_PTR)info.lpBaseOfDll && !lstrcmpA(g_modules[k].name, name)) { known = true; break; }
        if (known || g_moduleCount >= 768) continue;
        LoggedModule& m = g_modules[g_moduleCount];
        m.base = (ULONG_PTR)info.lpBaseOfDll; m.size = info.SizeOfImage; lstrcpynA(m.name, name, sizeof(m.name));
        InterlockedIncrement(&g_moduleCount);
    }
}
static void Describe(ULONG_PTR a, char* out) {
    HMODULE h = nullptr;
    if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)a, &h) && h) {
        char path[MAX_PATH] = {}; GetModuleFileNameA(h, path, MAX_PATH - 1);
        wsprintfA(out, "%.200s+0x%lX", path, (DWORD)(a - (ULONG_PTR)h)); return;
    }
    for (LONG k = 0; k < g_moduleCount; k++)
        if (a >= g_modules[k].base && a < g_modules[k].base + g_modules[k].size) {
            wsprintfA(out, "%s+0x%lX (BOSALTILMIS)", g_modules[k].name, (DWORD)(a - g_modules[k].base)); return;
        }
    wsprintfA(out, "modul yok");
}
static LONG CALLBACK OnFault(EXCEPTION_POINTERS* e) {
    const EXCEPTION_RECORD* r = e->ExceptionRecord;
    if (r->ExceptionCode != EXCEPTION_ACCESS_VIOLATION || r->NumberParameters < 2 || InterlockedIncrement(&g_faults) > 20) return EXCEPTION_CONTINUE_SEARCH;
    char at[260], target[260], line[600];
    Describe((ULONG_PTR)r->ExceptionAddress, at); Describe((ULONG_PTR)r->ExceptionInformation[1], target);
    wsprintfA(line, "IHLAL kod=%.220s hedef=%p (%.220s) islem=%lu", at, (void*)r->ExceptionInformation[1], target, (DWORD)r->ExceptionInformation[0]);
    Log(line);
    void* stack[24]; const USHORT n = RtlCaptureStackBackTrace(0, 24, stack, nullptr);
    for (USHORT i = 0; i < n; i++) { Describe((ULONG_PTR)stack[i], at); wsprintfA(line, "  yigin %u: %.250s", i, at); Log(line); }
    return EXCEPTION_CONTINUE_SEARCH;
}
static void StartLog(HMODULE self) {
    GetModuleFileNameW(self, g_logPath, MAX_PATH - 16);
    wchar_t* slash = wcsrchr(g_logPath, L'\\');
    lstrcpyW(slash ? slash + 1 : g_logPath, L"GkHook.log");
    AddVectoredExceptionHandler(0, OnFault);
}
