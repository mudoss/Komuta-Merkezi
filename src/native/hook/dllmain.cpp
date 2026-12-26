#include <windows.h>
#include <d3d9.h>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <MinHook.h>
#include "osd_dxgi.h"
#include "osd_gl.h"

#include "frame.h"
#include "crashlog.h"
static thread_local int g_depth; // Present iç içe çağrılırsa kare iki kez sayılmasın

// Birden fazla iş parçacığı aynı anda sunum yapabilir; ortak çizim kaynakları tek seferde bir iş parçacığınındır.
static SRWLOCK g_drawLock = SRWLOCK_INIT;
// Aynı işlemde Vulkan katmanı sunum yapıyorsa OSD, ölçüm ve sınırlayıcı onundur (iki kez çizilmesin/sayılmasın).
static bool VulkanOwns() {
    typedef ULONGLONG (*LastFn)();
    static LastFn last; static ULONGLONG retry;
    if (!last && GetTickCount64() >= retry) {
        retry = GetTickCount64() + 1000;
        if (HMODULE m = GetModuleHandleW(sizeof(void*) == 8 ? L"GkVulkan64.dll" : L"GkVulkan32.dll"))
            last = (LastFn)(void*)GetProcAddress(m, "gkVkLastPresent");
    }
    if (!last) return false;
    const ULONGLONG at = last();                      // önce oku: başka iş parçacığı güncelliyor olabilir
    return at && GetTickCount64() < at + 1000;
}
#define FRAME(api, skip, draw, call) do { const bool shown = g_depth++ == 0 && !(skip) && !VulkanOwns(); if (shown) { if (AppAlive() && !Excluded() && g_shared->osdOn) { AcquireSRWLockExclusive(&g_drawLock); draw; ReleaseSRWLockExclusive(&g_drawLock); } OnFrame(api); } auto r = call; if (shown) AfterPresent(); --g_depth; return r; } while (0)

// Oyunun kullandığı Direct3D sürümü (aygıt arabiriminden); sarmalayıcı zincir değişince yeniden belirlenir.
static int DxgiApi(IDXGISwapChain* sc) {
    static IDXGISwapChain* last = nullptr; static int api = 11;
    if (sc != last) {
        last = sc; api = 11; IUnknown* d = nullptr;
        if (SUCCEEDED(sc->GetDevice(__uuidof(ID3D12Device), (void**)&d))) { api = 12; d->Release(); }
        else if (SUCCEEDED(sc->GetDevice(__uuidof(ID3D10Device), (void**)&d))) { api = 10; d->Release(); }
    }
    return api;
}

typedef HRESULT(STDMETHODCALLTYPE* PresentFn)(IDXGISwapChain*, UINT, UINT);
typedef HRESULT(STDMETHODCALLTYPE* Present1Fn)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
typedef HRESULT(STDMETHODCALLTYPE* Present9Fn)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
typedef HRESULT(STDMETHODCALLTYPE* Present9ExFn)(IDirect3DDevice9Ex*, const RECT*, const RECT*, HWND, const RGNDATA*, DWORD);
typedef HRESULT(STDMETHODCALLTYPE* SwapPresent9Fn)(IDirect3DSwapChain9*, const RECT*, const RECT*, HWND, const RGNDATA*, DWORD);
typedef BOOL(WINAPI* SwapFn)(HDC);
static SwapFn oWglSwap, oGdiSwap;
static PresentFn oPresent; static Present1Fn oPresent1; static Present9Fn oPresent9;
static Present9ExFn oPresent9Ex; static SwapPresent9Fn oSwap9;

typedef HRESULT(STDMETHODCALLTYPE* ResizeFn)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
typedef HRESULT(STDMETHODCALLTYPE* Resize1Fn)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT, const UINT*, IUnknown* const*);
static ResizeFn oResize; static Resize1Fn oResize1;
static HRESULT STDMETHODCALLTYPE hResize(IDXGISwapChain* s, UINT n, UINT w, UINT h, DXGI_FORMAT f, UINT flags) {
    AcquireSRWLockExclusive(&g_drawLock); OsdBeforeResize(); ReleaseSRWLockExclusive(&g_drawLock); return oResize(s, n, w, h, f, flags);
}
static HRESULT STDMETHODCALLTYPE hResize1(IDXGISwapChain3* s, UINT n, UINT w, UINT h, DXGI_FORMAT f, UINT flags, const UINT* masks, IUnknown* const* queues) {
    AcquireSRWLockExclusive(&g_drawLock); OsdBeforeResize(); ReleaseSRWLockExclusive(&g_drawLock); return oResize1(s, n, w, h, f, flags, masks, queues);
}

static HRESULT STDMETHODCALLTYPE hPresent(IDXGISwapChain* s, UINT sync, UINT flags) {
    static bool first = true;
    if (first) { first = false; RememberModules(); Log(DxgiApi(s) == 12 ? "ilk kare: D3D12" : DxgiApi(s) == 10 ? "ilk kare: D3D10" : "ilk kare: D3D11"); }
    FRAME(DxgiApi(s), flags & DXGI_PRESENT_TEST, DrawOsdDxgi(s), oPresent(s, sync, flags));
}
static HRESULT STDMETHODCALLTYPE hPresent1(IDXGISwapChain1* s, UINT sync, UINT flags, const DXGI_PRESENT_PARAMETERS* p) {
    FRAME(DxgiApi(s), flags & DXGI_PRESENT_TEST, DrawOsdDxgi(s), oPresent1(s, sync, flags, p));
}
static HRESULT STDMETHODCALLTYPE hPresent9(IDirect3DDevice9* d, const RECT* a, const RECT* b, HWND w, const RGNDATA* r_) {
    FRAME(9, false, DrawOsd9(d), oPresent9(d, a, b, w, r_));
}
static HRESULT STDMETHODCALLTYPE hPresent9Ex(IDirect3DDevice9Ex* d, const RECT* a, const RECT* b, HWND w, const RGNDATA* r_, DWORD f) {
    FRAME(9, false, DrawOsd9(d), oPresent9Ex(d, a, b, w, r_, f));
}
static HRESULT STDMETHODCALLTYPE hSwap9(IDirect3DSwapChain9* s, const RECT* a, const RECT* b, HWND w, const RGNDATA* r_, DWORD f) {
    FRAME(9, false, DrawOsd9(s), oSwap9(s, a, b, w, r_, f));
}
static BOOL WINAPI hWglSwap(HDC dc) { FRAME(20, false, DrawOsdGL(dc), oWglSwap(dc)); }
static BOOL WINAPI hGdiSwap(HDC dc) { FRAME(20, false, DrawOsdGL(dc), oGdiSwap(dc)); }
static void Hook(void* target, void* detour, void* original) {
    if (MH_CreateHook(target, detour, (void**)original) == MH_OK) MH_EnableHook(target);
}
#define VT(obj) (*(void***)(obj))

// DirectX 10, 11 ve 12 hepsi DXGI Present üzerinden geçer.
static void HookDxgi(HWND wnd) {
    DXGI_SWAP_CHAIN_DESC d = {};
    d.BufferCount = 1; d.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; d.OutputWindow = wnd;
    d.SampleDesc.Count = 1; d.Windowed = TRUE;
    IDXGISwapChain* sc = nullptr; ID3D11Device* dev = nullptr;
    if (FAILED(D3D11CreateDeviceAndSwapChain(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0,
            D3D11_SDK_VERSION, &d, &sc, &dev, nullptr, nullptr))) return;
    Hook(VT(sc)[8], (void*)hPresent, &oPresent);
    Hook(VT(sc)[13], (void*)hResize, &oResize);
    IDXGISwapChain3* sc3 = nullptr;
    if (SUCCEEDED(sc->QueryInterface(__uuidof(IDXGISwapChain3), (void**)&sc3))) {
        Hook(VT(sc3)[39], (void*)hResize1, &oResize1);
        sc3->Release();
    }
    IDXGISwapChain1* sc1 = nullptr;
    if (SUCCEEDED(sc->QueryInterface(__uuidof(IDXGISwapChain1), (void**)&sc1))) {
        Hook(VT(sc1)[22], (void*)hPresent1, &oPresent1);
        sc1->Release();
    }
    sc->Release(); dev->Release();
}

static void HookD3D9(HWND wnd) {
    IDirect3D9Ex* d3d = nullptr;
    if (FAILED(Direct3DCreate9Ex(D3D_SDK_VERSION, &d3d))) return;
    D3DPRESENT_PARAMETERS pp = {};
    pp.Windowed = TRUE; pp.SwapEffect = D3DSWAPEFFECT_DISCARD; pp.hDeviceWindow = wnd;
    IDirect3DDevice9Ex* dev = nullptr;
    if (SUCCEEDED(d3d->CreateDeviceEx(D3DADAPTER_DEFAULT, D3DDEVTYPE_HAL, wnd,
            D3DCREATE_SOFTWARE_VERTEXPROCESSING, &pp, nullptr, &dev))) {
        Hook(VT(dev)[17], (void*)hPresent9, &oPresent9);
        Hook(VT(dev)[121], (void*)hPresent9Ex, &oPresent9Ex);
        IDirect3DSwapChain9* sc = nullptr;
        if (SUCCEEDED(dev->GetSwapChain(0, &sc))) { Hook(VT(sc)[3], (void*)hSwap9, &oSwap9); sc->Release(); }
        dev->Release();
    }
    d3d->Release();
}

static void HookGl() {
    if (HMODULE gl = LoadLibraryW(L"opengl32.dll"))
        if (auto f = GetProcAddress(gl, "wglSwapBuffers")) Hook((void*)f, (void*)hWglSwap, &oWglSwap);
    if (HMODULE gdi = GetModuleHandleW(L"gdi32.dll"))
        if (auto f = GetProcAddress(gdi, "SwapBuffers")) Hook((void*)f, (void*)hGdiSwap, &oGdiSwap);
}

static DWORD WINAPI Init(LPVOID) {
    HWND wnd = CreateWindowExW(0, L"STATIC", L"", WS_OVERLAPPED, 0, 0, 8, 8, nullptr, nullptr, nullptr, nullptr);
    Log("kurulum basladi"); RememberModules();
    if (wnd && MH_Initialize() == MH_OK) {
        HookDxgi(wnd); RememberModules(); Log("DXGI kancalandi");
        HookD3D9(wnd); RememberModules(); Log("D3D9 kancalandi");
        HookGl(); Log("OpenGL kancalandi");
        if (void* e = ExecuteAddress()) Hook(e, (void*)hExecute, &oExecute);
        RememberModules(); Log("D3D12 kancalandi; kurulum bitti");
    }
    if (wnd) DestroyWindow(wnd);
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(self);
        HMODULE pin; // kancalar kurulu kaldığı sürece DLL boşaltılmamalı
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, (LPCWSTR)&Init, &pin);
        StartLog(self);
        if (HANDLE t = CreateThread(nullptr, 0, Init, nullptr, 0, nullptr)) CloseHandle(t);
    }
    return TRUE;
}
