// Kullanım: injector.exe <pid> <dll tam yolu>. x86 ve x64 olarak ayrı derlenir.
// Çıkış: 0 tamam, 1 parametre, 2 erişim yok, 3 anti-cheat, 4 yanlış mimari, 5 yükleme hatası
#include <windows.h>
#include <tlhelp32.h>
#include <wchar.h>

static bool AntiCheatRunning() {
    static const wchar_t* names[] = { L"BEService.exe", L"BEService_x64.exe", L"EasyAntiCheat.exe",
        L"EasyAntiCheat_EOS.exe", L"vgc.exe", L"FACEITService.exe" };
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return true; // emin değilsek yükleme
    PROCESSENTRY32W e = { sizeof(e) };
    bool found = false;
    for (BOOL ok = Process32FirstW(snap, &e); ok && !found; ok = Process32NextW(snap, &e))
        for (auto n : names) if (!_wcsicmp(e.szExeFile, n)) found = true;
    CloseHandle(snap);
    return found;
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 3) return 1;
    if (AntiCheatRunning()) return 3;
    HANDLE p = OpenProcess(PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION |
                           PROCESS_VM_WRITE | PROCESS_VM_READ, FALSE, wcstoul(argv[1], nullptr, 10));
    if (!p) return 2;
    BOOL self = FALSE, target = FALSE;
    IsWow64Process(GetCurrentProcess(), &self);
    IsWow64Process(p, &target);
    if (self != target) { CloseHandle(p); return 4; }
    SIZE_T size = (wcslen(argv[2]) + 1) * sizeof(wchar_t);
    void* mem = VirtualAllocEx(p, nullptr, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    int result = 5;
    if (mem && WriteProcessMemory(p, mem, argv[2], size, nullptr)) {
        auto load = (LPTHREAD_START_ROUTINE)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "LoadLibraryW");
        if (HANDLE t = CreateRemoteThread(p, nullptr, 0, load, mem, 0, nullptr)) {
            if (WaitForSingleObject(t, 10000) == WAIT_OBJECT_0) {
                DWORD code = 0;
                if (GetExitCodeThread(t, &code) && code) result = 0;
                VirtualFreeEx(p, mem, 0, MEM_RELEASE);
            }
            CloseHandle(t);
        }
    }
    CloseHandle(p);
    return result;
}
