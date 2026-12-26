// Vulkan örtük katmanı (implicit layer): vkQueuePresentKHR'de OSD çizer, FPS sınırlar ve kare süresi kaydeder.
// Oyuna DLL enjekte edilmez; Vulkan yükleyicisi katmanı manifest üzerinden yükler.
#include <windows.h>
#define VK_NO_PROTOTYPES
#include <map>
#include <memory>
#include <vector>
#include <mutex>
#include <string.h>
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>
#include "frame.h"
#include "osd_map.h"
#include "osd_vk.h"

static std::mutex g_mx;
// Bazı sürücüler Vulkan karesini içeride DXGI (D3D12) ile sunar. DirectX kancası bunu buradan öğrenip geri durur.
static volatile ULONGLONG g_vkPresentAt;
extern "C" __declspec(dllexport) ULONGLONG gkVkLastPresent() { return g_vkPresentAt; }
static PFN_vkGetInstanceProcAddr g_gipa; static VkInstance g_instance;

struct Chain {                    // bir takas zinciri: bilgisi ve (ilk sunumda kurulan) OSD kaynakları
    VkFormat format; VkExtent2D extent; std::vector<VkImage> images;
    VkOsdSwapchain osd; bool tried = false, ready = false;
};
struct Device {
    VkOsdDevice osd; bool canDraw = false;
    PFN_vkGetDeviceProcAddr gdpa = nullptr;
    PFN_vkQueuePresentKHR present = nullptr;
    PFN_vkGetDeviceQueue getQueue = nullptr; PFN_vkGetDeviceQueue2 getQueue2 = nullptr;
    PFN_vkCreateSwapchainKHR createSwapchain = nullptr; PFN_vkDestroySwapchainKHR destroySwapchain = nullptr;
    PFN_vkGetSwapchainImagesKHR getImages = nullptr;
    std::vector<VkQueueFamilyProperties> families;
    std::map<VkQueue, uint32_t> queues;                          // kuyruk -> aile
    std::map<VkSwapchainKHR, std::unique_ptr<Chain>> chains;
};
static std::map<void*, std::unique_ptr<Device>> g_devices;      // dağıtım anahtarı -> cihaz
static inline void* Key(void* h) { return *(void**)h; }
static Device* Find(void* handle) {                             // g_mx tutulurken
    auto it = g_devices.find(Key(handle));
    return it == g_devices.end() ? nullptr : it->second.get();
}

static VKAPI_ATTR VkResult VKAPI_CALL gkCreateInstance(const VkInstanceCreateInfo* ci, const VkAllocationCallbacks* a, VkInstance* out) {
    auto* link = (VkLayerInstanceCreateInfo*)ci->pNext;
    while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO))
        link = (VkLayerInstanceCreateInfo*)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr gipa = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    auto create = (PFN_vkCreateInstance)gipa(VK_NULL_HANDLE, "vkCreateInstance");
    VkResult r = create ? create(ci, a, out) : VK_ERROR_INITIALIZATION_FAILED;
    if (r == VK_SUCCESS) { std::lock_guard<std::mutex> l(g_mx); g_gipa = gipa; g_instance = *out; }
    return r;
}

static VKAPI_ATTR VkResult VKAPI_CALL gkCreateDevice(VkPhysicalDevice pd, const VkDeviceCreateInfo* ci, const VkAllocationCallbacks* a, VkDevice* out) {
    VkLayerDeviceCreateInfo* link = nullptr; PFN_vkSetDeviceLoaderData setData = nullptr;
    for (auto* p = (VkLayerDeviceCreateInfo*)ci->pNext; p; p = (VkLayerDeviceCreateInfo*)p->pNext) {
        if (p->sType != VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO) continue;
        if (p->function == VK_LAYER_LINK_INFO) link = p;
        else if (p->function == VK_LOADER_DATA_CALLBACK) setData = p->u.pfnSetDeviceLoaderData;
    }
    if (!link) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr gipa = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr gdpa = link->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    VkInstance inst; { std::lock_guard<std::mutex> l(g_mx); inst = g_instance; }
    auto create = (PFN_vkCreateDevice)gipa(inst, "vkCreateDevice");
    VkResult r = create ? create(pd, ci, a, out) : VK_ERROR_INITIALIZATION_FAILED;
    if (r != VK_SUCCESS) return r;

    auto dev = std::make_unique<Device>();
    const VkDevice d = *out;
    dev->gdpa = gdpa;
    dev->present = (PFN_vkQueuePresentKHR)gdpa(d, "vkQueuePresentKHR");
    dev->getQueue = (PFN_vkGetDeviceQueue)gdpa(d, "vkGetDeviceQueue");
    dev->getQueue2 = (PFN_vkGetDeviceQueue2)gdpa(d, "vkGetDeviceQueue2");
    dev->createSwapchain = (PFN_vkCreateSwapchainKHR)gdpa(d, "vkCreateSwapchainKHR");
    dev->destroySwapchain = (PFN_vkDestroySwapchainKHR)gdpa(d, "vkDestroySwapchainKHR");
    dev->getImages = (PFN_vkGetSwapchainImagesKHR)gdpa(d, "vkGetSwapchainImagesKHR");
    auto memory = (PFN_vkGetPhysicalDeviceMemoryProperties)gipa(inst, "vkGetPhysicalDeviceMemoryProperties");
    auto families = (PFN_vkGetPhysicalDeviceQueueFamilyProperties)gipa(inst, "vkGetPhysicalDeviceQueueFamilyProperties");
    dev->canDraw = dev->osd.Load(d, gdpa) && memory && families && setData && dev->getImages;
    if (dev->canDraw) {
        memory(pd, &dev->osd.memory); dev->osd.setLoaderData = setData;
        uint32_t n = 0; families(pd, &n, nullptr); dev->families.resize(n); families(pd, &n, dev->families.data());
    }
    std::lock_guard<std::mutex> l(g_mx);
    g_devices[Key(d)] = std::move(dev);
    return r;
}

static VKAPI_ATTR void VKAPI_CALL gkGetDeviceQueue(VkDevice d, uint32_t f, uint32_t i, VkQueue* q) {
    std::lock_guard<std::mutex> l(g_mx);
    if (Device* dev = Find(d)) { dev->getQueue(d, f, i, q); if (*q) dev->queues[*q] = f; }
}
static VKAPI_ATTR void VKAPI_CALL gkGetDeviceQueue2(VkDevice d, const VkDeviceQueueInfo2* info, VkQueue* q) {
    std::lock_guard<std::mutex> l(g_mx);
    if (Device* dev = Find(d)) { dev->getQueue2(d, info, q); if (*q) dev->queues[*q] = info->queueFamilyIndex; }
}

static VKAPI_ATTR VkResult VKAPI_CALL gkCreateSwapchainKHR(VkDevice d, const VkSwapchainCreateInfoKHR* ci, const VkAllocationCallbacks* a, VkSwapchainKHR* out) {
    std::lock_guard<std::mutex> l(g_mx);
    Device* dev = Find(d);
    if (!dev) return VK_ERROR_INITIALIZATION_FAILED;
    VkSwapchainCreateInfoKHR info = *ci;
    info.imageUsage |= VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;          // üstüne çizebilmek için
    bool draw = dev->canDraw && !(Connect() && Excluded())
        && ci->presentMode != VK_PRESENT_MODE_SHARED_DEMAND_REFRESH_KHR && ci->presentMode != VK_PRESENT_MODE_SHARED_CONTINUOUS_REFRESH_KHR
        && !(ci->flags & VK_SWAPCHAIN_CREATE_PROTECTED_BIT_KHR);
    VkResult r = dev->createSwapchain(d, draw ? &info : ci, a, out);
    if (r != VK_SUCCESS && draw) { draw = false; r = dev->createSwapchain(d, ci, a, out); }   // oyun asla bozulmasın
    if (r != VK_SUCCESS || !draw) return r;
    auto chain = std::make_unique<Chain>();
    chain->format = ci->imageFormat; chain->extent = ci->imageExtent;
    uint32_t n = 0;
    if (dev->getImages(d, *out, &n, nullptr) == VK_SUCCESS && n) {
        chain->images.resize(n);
        if (dev->getImages(d, *out, &n, chain->images.data()) == VK_SUCCESS) dev->chains[*out] = std::move(chain);
    }
    return r;
}

static VKAPI_ATTR void VKAPI_CALL gkDestroySwapchainKHR(VkDevice d, VkSwapchainKHR sc, const VkAllocationCallbacks* a) {
    std::lock_guard<std::mutex> l(g_mx);
    Device* dev = Find(d);
    if (!dev) return;
    auto it = dev->chains.find(sc);
    if (it != dev->chains.end()) { it->second->osd.Destroy(); dev->chains.erase(it); }
    dev->destroySwapchain(d, sc, a);
}

// g_mx tutulurken. OSD çizildiyse sunumun beklemesi gereken semaforu döndürür.
static VkSemaphore DrawOsdVk(Device* dev, VkQueue q, const VkPresentInfoKHR* pi) {
    if (!AppAlive() || Excluded() || !g_shared->osdOn || !pi->swapchainCount) return VK_NULL_HANDLE;
    auto it = dev->chains.find(pi->pSwapchains[0]);
    auto family = dev->queues.find(q);
    if (it == dev->chains.end() || family == dev->queues.end()) return VK_NULL_HANDLE;
    if (family->second >= dev->families.size() || !(dev->families[family->second].queueFlags & VK_QUEUE_GRAPHICS_BIT)) return VK_NULL_HANDLE;
    Chain& c = *it->second;
    if (c.ready && c.osd.Family() != family->second) return VK_NULL_HANDLE;
    const OsdScene* s = OsdCurrent((int)c.extent.width, (int)c.extent.height);
    if (!s) return VK_NULL_HANDLE;
    if (!c.tried) {
        c.tried = true;
        c.ready = c.osd.Init(&dev->osd, c.images.data(), (uint32_t)c.images.size(), c.format, c.extent, family->second, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR);
        if (!c.ready) c.osd.Destroy();
    }
    if (!c.ready) return VK_NULL_HANDLE;
    return c.osd.Draw(q, pi->pImageIndices[0], s, pi->waitSemaphoreCount, pi->pWaitSemaphores);
}

static VKAPI_ATTR VkResult VKAPI_CALL gkQueuePresent(VkQueue q, const VkPresentInfoKHR* pi) {
    static thread_local int depth;
    g_vkPresentAt = GetTickCount64();             // alttaki sunumdan ÖNCE işaretlenir
    PFN_vkQueuePresentKHR next = nullptr;
    VkPresentInfoKHR info = *pi;
    VkSemaphore done = VK_NULL_HANDLE;
    {
        std::lock_guard<std::mutex> l(g_mx);
        Device* dev = Find(q);
        if (!dev) return VK_ERROR_DEVICE_LOST;
        next = dev->present;
        if (depth == 0) done = DrawOsdVk(dev, q, pi);
    }
    if (done) { info.waitSemaphoreCount = 1; info.pWaitSemaphores = &done; }
    if (depth++ == 0) OnFrame(30);                 // önce OSD çizilir, sonra sınırlayıcı bekler
    VkResult r = next(q, &info);
    if (--depth == 0) AfterPresent();
    return r;
}

static VKAPI_ATTR void VKAPI_CALL gkDestroyDevice(VkDevice d, const VkAllocationCallbacks* a) {
    PFN_vkGetDeviceProcAddr gdpa = nullptr;
    {
        std::lock_guard<std::mutex> l(g_mx);
        auto it = g_devices.find(Key(d));
        if (it == g_devices.end()) return;
        for (auto& c : it->second->chains) c.second->osd.Destroy();
        gdpa = it->second->gdpa;
        g_devices.erase(it);
    }
    ((PFN_vkDestroyDevice)gdpa(d, "vkDestroyDevice"))(d, a);
}

// Kancaladığımız cihaz işlevleri.
static PFN_vkVoidFunction Own(const char* n) {
    if (!strcmp(n, "vkQueuePresentKHR")) return (PFN_vkVoidFunction)gkQueuePresent;
    if (!strcmp(n, "vkGetDeviceQueue")) return (PFN_vkVoidFunction)gkGetDeviceQueue;
    if (!strcmp(n, "vkGetDeviceQueue2")) return (PFN_vkVoidFunction)gkGetDeviceQueue2;
    if (!strcmp(n, "vkCreateSwapchainKHR")) return (PFN_vkVoidFunction)gkCreateSwapchainKHR;
    if (!strcmp(n, "vkDestroySwapchainKHR")) return (PFN_vkVoidFunction)gkDestroySwapchainKHR;
    if (!strcmp(n, "vkDestroyDevice")) return (PFN_vkVoidFunction)gkDestroyDevice;
    return nullptr;
}

extern "C" {
__declspec(dllexport) VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL gkGetDeviceProcAddr(VkDevice d, const char* n) {
    if (!strcmp(n, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)gkGetDeviceProcAddr;
    PFN_vkGetDeviceProcAddr next = nullptr;
    { std::lock_guard<std::mutex> l(g_mx); if (Device* dev = Find(d)) next = dev->gdpa; }
    PFN_vkVoidFunction real = next ? next(d, n) : nullptr;
    PFN_vkVoidFunction own = Own(n);
    return real && own ? own : real;               // etkin olmayan uzantı işlevleri yokmuş gibi kalır
}
__declspec(dllexport) VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL gkGetInstanceProcAddr(VkInstance i, const char* n) {
    if (!strcmp(n, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)gkGetInstanceProcAddr;
    if (!strcmp(n, "vkCreateInstance")) return (PFN_vkVoidFunction)gkCreateInstance;
    if (!strcmp(n, "vkCreateDevice")) return (PFN_vkVoidFunction)gkCreateDevice;
    if (!strcmp(n, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)gkGetDeviceProcAddr;
    PFN_vkGetInstanceProcAddr next; { std::lock_guard<std::mutex> l(g_mx); next = g_gipa; }
    return next ? next(i, n) : nullptr;
}
VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* v) {
    if (v->loaderLayerInterfaceVersion < 2) return VK_ERROR_INITIALIZATION_FAILED;
    v->loaderLayerInterfaceVersion = 2;
    v->pfnGetInstanceProcAddr = gkGetInstanceProcAddr;
    v->pfnGetDeviceProcAddr = gkGetDeviceProcAddr;
    v->pfnGetPhysicalDeviceProcAddr = nullptr;
    return VK_SUCCESS;
}
}
BOOL WINAPI DllMain(HINSTANCE h, DWORD r, LPVOID) { if (r == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(h); return TRUE; }
